# 29 — پلن خرید و نقل‌قول فاکتور

> **English summary**: Slice 2 and the payer move of slice 3. A `PricingPlan` belongs to one user group, carries the calculator script, and constrains any of days, traffic, connections and bandwidth. Estimate, renewal and a new account share `IPlanPurchase`: the actor's group, except an admin prices the target user. ~~The target must have `AllowSelfService`.~~ (Superseded 2026-12-07, Docs/40 D3: the payer follows the ladder matrix — a dependent pays from its manager's wallet, every other target from its own.) The invoice stores the quote (`PlanId`, price, four limits) and `ActorId`. Settlement charges that price and does not compile the calculator again. The website plan derives days from traffic with the old formula. `Price` is only the public catalog. `SimultaneousUser` is nullable; null becomes `limitIp` 0 on x-ui and shared-users 0 on User Manager. The calculator contract is typed: the script implements `IPlanCalculator.Compute(PlanCalcInput) → PlanQuote` with `required` axes (an explicit `null` is unlimited) and a host-owned `PlanId`. The invoice action is routing only; the limits come from the invoice quote, and a plan's script is compiled once per process, validated at startup.

## گروه قیمت

| عامل | گروه | کیف |
|---|---|---|
| خود کاربر | گروه عامل | عامل |
| مدیر برای زیرمجموعه | گروه مدیر | مدیر |
| ادمین | گروه کاربر هدف | کاربر هدف |

مقدار روی محوری که پلن تعیین نکرده دور ریخته می‌شود و محاسبه‌گر آن محور را پر می‌کند. `null` در خروجی یعنی نامحدود. یک محور وقتی «تعیین‌شده» است که پایه و سقفش هر دو پر باشند (`CK_PricingPlan_*` جفت را کامل نگه می‌دارد).

**پلن کدام است:** درخواست `PlanId` اختیاری دارد؛ `null` یعنی گروه باید دقیقاً یک پلن فعال داشته باشد، وگرنه «پلن خرید مشخص نشده است!». picker پلن در فرم اجرا شده است (Docs/34: endpoint فهرست + کارت‌ها + منوی محورها از کرانه‌های پلن).

**مسیر خواندن:** `IPricingPlanRepository.GetForPurchase` فهرست پلن‌های فعال گروه را بدون ستون اسکریپت ولی با کرانه‌های محور در یک کوئری می‌آورد (فیلتر realm در SQL؛ پلن بدون realm در همهٔ realmها عرضه می‌شود) و `GetForQuote` اسکریپت و `GroupCode` پلن انتخابی را در یک کوئری دیگر. نقل‌قول = ۲ کوئری.

## قرارداد محاسبه‌گر

> **Planned amendment by [Docs/50](50-sequential-renewal.md) D4/D5/D12 — not implemented:** a quote with both `Days` and `TrafficBytes` NULL is rejected by `EnsureValid` (D4); the plan gains a `RefundBasis` setting (Time / Traffic / Max) snapshotted on the invoice quote like `StartsOnFirstAuth` (D5); the `State*` inputs leave `PlanCalcInput` (D12 — check `CalculatorCode` for `input.State` before the removal).

`PricingPlan.CalculatorCode` (`NVARCHAR(MAX)` — متن یونیکد) یک کلاس C# بدون state به نام `Calculator` است که `IPlanCalculator` را پیاده می‌کند (`Domain/Plan/PlanQuote.cs`)؛ `PriceCalculator` (`Infrastructure/Services/PriceCalculator.cs`، Singleton) آن را یک‌بار per plan per process با Roslyn کامپایل می‌کند و مستقیم صدا می‌زند — بدون JSON و بدون reflection:

- `PlanQuote Compute(PlanCalcInput input)` — ورودی read-only (داده‌ی تماس یا رمز ندارد)؛ خروجی `PlanQuote`.
- `Price` و پنج محور `required` هستند (`Days`/`Connections`/`TrafficBytes`/`Bandwidth` + `BandwidthBurst` از Docs/37): `null` یعنی نامحدود/بی-burst و باید **صریح** نوشته شود؛ محور جاافتاده خطای کامپایل است (CS9035)، نه مقدار پیش‌فرض.
- `PlanId` را میزبان روی `plan.Id` می‌گذارد؛ اسکریپت آن را نمی‌نویسد.
- شکست قرارداد `UserException` است: کلاس `Calculator` نیست / `IPlanCalculator` را پیاده نکرده / کامپایل نشد (diagnostics در detail). exception خودِ فرمول بدون wrap می‌ماند (500 + Error log).
- **پس‌شرط خروجی** (هم `UserException` «خروجی محاسبه‌گر پلن نامعتبر است!»): `Price ≥ 0`؛ هر محور غیر-null یک محدودیت واقعی است — `Days > 0`، `Connections ≥ 1`، `TrafficBytes > 0`، `1 ≤ Bandwidth ≤ 255` (`Renewal.RateLimitInMeg` از نوع TINYINT است) و burst (Docs/37 D2): `null` یعنی بدون burst؛ ست باید پایه داشته باشد و `پایه ≤ BandwidthBurst ≤ 255`. صفر رد می‌شود چون در x-ui/UM یعنی «نامحدود پنهان» یا اکانت منقضی. `CK_PricingPlan_AxisRanges` همان کرانه‌ها را روی سقف پلن می‌گذارد.
- **پهنای باند نامتقارن پشتیبانی نمی‌شود** (۲۰۲۶-۱۲-۰۵، Docs/37): محور `Bandwidth` یک عدد متقارن است (`Renewal.RateLimitInMeg` TINYINT، ۱..۲۵۵ مگ)؛ ترکیب «۸ مگ دانلود / ۴ مگ آپلود» در مدل جایی ندارد. تصمیم معوقِ «burst روی پهنای باند» **اجرا شد** (Docs/37): جفت متقارن `Bandwidth`/`BandwidthBurst` از محاسبه‌گر تا ستون `Renewal.RateLimitBurstInMeg` می‌رود؛ نامتقارن همچنان نه.
- اسکریپت در `AssemblyLoadContext.Default` لود می‌شود تا type identity با `PhotonBypass.Domain` یکی باشد.
- **یک اسکریپت per plan per process** (IDEAS 1): اولین اسکریپت تا restart می‌ماند. compile زیر `Lazy` فقط یک‌بار و بدون تکرار همزمان انجام می‌شود؛ خطای compile/قرارداد کش می‌شود و همان exception را هر بار برمی‌گرداند. اسکریپتِ متفاوتی که حین اجرا برسد یک‌بار با `Log.Warning` گزارش می‌شود و نادیده گرفته می‌شود — ویرایش اسکریپت با restart اعمال می‌شود.
- **کامپایل در startup:** `PlanCalculatorWarmup` همهٔ پلن‌ها را در بالا آمدن host کامپایل می‌کند؛ پلن خراب در لاگ boot دیده می‌شود (نه در خرید مشتری) و اولین درخواست هزینهٔ compile را نمی‌پردازد. همین متد (`IPriceCalculator.GetCalculator`) بعداً «اعتبارسنجی هنگام ذخیرهٔ پلن» است.
- اسکریپت پلن `website` دو mirror دارد: `WebsitePlanCalculator.Source` و بلاک refresh گاردشده در `PricingPlan.sql` (seed حذف شده — Docs/35 D6؛ گارد به «هر متن پیش از burst» گسترش یافت، Docs/37 §۵) — با هم تغییر می‌کنند؛ `PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource` آن‌ها را pin می‌کند. محور ترافیکِ باز را `null` برمی‌گرداند (نامحدود)، نه سهم صفر.

## رشتهٔ action و تسویه

`Invoice.Action` فقط route است؛ محدودیت‌های خرید در ستون‌های نقل‌قول فاکتور هستند و در تسویه دوباره محاسبه نمی‌شوند. تسویه **همیشه فاکتور می‌خواهد** (`SettlePurchase` بدون `invoice_code` دیگر مسیر ندارد؛ فاکتور غایب → `UserException` «فاکتور تسویه پیدا نشد!»):

| خرید | action |
|---|---|
| تمدید | `{vpn}t` (+ `|{realm}r` وقتی realm عوض می‌شود) |
| اکانت جدید | `n|{vpn}t|{owner}o|{realm}r` |

`PurchaseActionBuilder` می‌نویسد و `PurchaseActionParser` می‌خواند (`Application/Plan/`). `PurchaseLimits.From(invoice, action)` منبع واحد است: با `PlanId` روی فاکتور ستون‌های `Quote*` (null = نامحدود، پهنای باند و burst هم included — Docs/37)، و در نبود آن توکن‌های قدیمی `u|d|g` — که فقط فاکتورهای صادرشده پیش از این release دارند و باید کامل باشند (توکن burst ندارند: legacy بدون burst تسویه می‌شود). `InvoiceRepository.Insert` هر هفت ستون (`PlanId`, `QuoteUsers`, `QuoteDays`, `QuoteTraffic`, `QuoteBandwidth`, `QuoteBandwidthBurst`, `ActorId`) را می‌نویسد و `ReadColumns` می‌خواند.

سقف اتصال کوچک‌تر شد (`RenewalConnectionCloseTest`): sessionهای کاربر فقط وقتی بسته می‌شوند که پلن قبلی و جدید هر دو محدود باشند و جدید کوچک‌تر؛ پلن نامحدود هیچ‌وقت session نمی‌بندد.

## مسیر ادمین در فرانت

`RenewalResult.Payer` یوزرنیم صاحب کیفی است که فاکتور روی آن صادر شده: کاربر هدف برای ادمین، عامل برای بقیه. `renewal.component` صفحهٔ پرداخت را در نمای پرداخت‌کننده باز می‌کند (`payment?invoice=…&target={payer}`) و فقط وقتی پرداخت‌کننده خودِ کاربر است موجودی نمایشی را از پاسخ به‌روز می‌کند. در نمای on-behalf کیف پول پنهان است (D6/D10)، پس ادمین با رسید پرداخت می‌کند؛ تأیید خودکار و هدیهٔ خالص‌صفر باقی‌ماندهٔ بخش ۳ است.

## گزارش

تمدیدها از `Renewal` خوانده می‌شوند. نامحدود در مرتب‌سازی بزرگ‌ترین مقدار است (`NULL` یک سمت). `LEFT JOIN Wallet` (تمدید بدون debit قیمت ندارد و در تهِ مرتب‌سازی قیمت می‌آید)، wildcardهای LIKE escape می‌شوند، سقف ۲۰۰ ردیف، و `CreatedTitle` تاریخ شمسی در اپلیکیشن پر می‌شود. فرانت بایت را با `printTraffic` چاپ می‌کند (Docs/24 D8).
