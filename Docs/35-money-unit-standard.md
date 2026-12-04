# ۳۵ — استاندارد واحد پول: تومان در ذخیره، نمایش ۱:۱، هزارتومان فقط در لیست کاربران

> **English summary**: Decision record of 2026-12-04 for the money-unit standard. Before it, the DB/wire unit was **hezar-toman** (thousand Toman, INT) but the display layer was split: 8 frontend surfaces multiplied ×1000 through `printMoney` while the history page, the groups threshold, both wallet inputs and every email/Telegram message showed the raw number labeled «تومان» — the same stored value read as two different amounts, and the top-up modal's typed number reappeared on the invoice ×1000 (the reported bug). **D1** — the storage/wire unit becomes **real Toman**; no data migration: the financial tables were still empty (owner-confirmed; a Docs/19 §4 pre-deploy check verifies it). **D2** — every money display is **1:1** (the exact stored number) through the one shared formatter `printMoney` — the money twin of the bytes rule (Docs/24 D8). **D3** — single exception: the admin users-list balance column shows **÷1000 hezar-toman** through the new `printHezarToman`, with the unit in the column label and a page hint. **D4** — money inputs are Toman (top-up modal, wallet adjust, groups threshold) — the typed top-up now equals the invoice number. **D5** — email/Telegram templates keep raw values: they become correct Toman automatically, no backend message change. **D6** — calculator scripts emit Toman: the formula lives in `WebsitePlanCalculator.Source` (the SQL seed is gone — dropped upstream, the plan is created manually), and a one-time guarded refresh in `PricingPlan.sql` converts an existing DB's old hezar-toman website script — the guard matches the old formula text so an operator-edited script is never overwritten; `PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource` pins the SQL copy to the source. **D7** — `IssueTopUp` bound rescales to `1..5_000_000` Toman. **D8** — the INT columns and `int` balance sums stay: the balance is a net aggregate, monthly traffic tops out around 2M Toman, and the 5M cap puts the SUM-overflow horizon (~2.1B net, ≈430 max top-ups undisturbed) decades away — a bigint/`long` ripple was rejected as an unnecessary API/model churn for that risk (owner decision, 2026-12-04).

**وضعیت:** پیاده‌شده، ۲۰۲۶-۱۲-۰۴. بک‌اند + فرانت + تست‌ها + مستندات در همان تغییر.

---

## ۱. مسئله

همان عدد ذخیره‌شده در دو سطح، دو مبلغ متفاوت خوانده می‌شد:

| سطح | مقیاس | نمونه (۲۳۰ ذخیره‌شده) |
|---|---|---|
| ۸ سطح فرانت از `printMoney` (هدر، فاکتور، هزینه تمدید، لیست کاربران، کارت کاربر، تاریخچه کیف پول، صف رسیدها، لیست تمدیدها) | ×1000 | ۲۳۰٬۰۰۰ «تومان» |
| صفحه تاریخچه، آستانه گروه، ورودی افزایش موجودی، فرم adjust ادمین، ایمیل‌ها و تلگرام | خام | ۲۳۰ «تومان» |

باگ گزارش‌شده از همین می‌آمد: عدد پیش‌فرض مودال «افزایش موجودی» (۱۰۰۰۰۰، مقیاس خام) روی فاکتور ×1000 دیده می‌شد. منبع واحدها: سند Docs/20 فاز ۳ («مبلغ هزارتومانی»)، برچسب فرم adjust، سقف ۱..۱۰۰۰۰۰ در `IssueTopUp` و فرمول seed پلن وب‌سایت.

## ۲. تصمیم‌ها

- **D1 — واحد ذخیره/سیم: تومان واقعی.** همان ستون‌های INT با معنای جدید؛ **بدون مهاجرت داده** — جداول مالی (Wallet، Invoice، `History.Price`، `UserGroup.Threshold`) هنوز رکورد ندارند (تأیید مالک، ۲۰۲۶-۱۲-۰۴). چک پیش‌انتشار در Docs/19 §4 این فرض را روی هر DB موجود می‌سنجد؛ اگر ردیف باشد، ابتدا باید ×1000 شود.
- **D2 — همه‌ی نمایش‌ها ۱:۱.** عدد دقیق ذخیره‌شده از یک فرمت‌کننده‌ی مشترک (`printMoney` = `Intl.NumberFormat('fa-IR')` با گارد `Number.isFinite`) — قرینه‌ی قاعده‌ی بایت Docs/24 D8: «واحد wire تنها واحد است؛ تبدیل فقط در مرز UI».
- **D3 — تنها استثنا: ستون موجودی لیست کاربران ادمین.** برای خوانایی **÷1000 (هزار تومان)** با `printHezarToman` (گرد به هزارِ کامل) چاپ می‌شود؛ واحد در عنوان ستون («موجودی (هزار تومان)») و در توضیح صفحه ذکر می‌شود. عدد دقیق (تومان) در کارت کاربر و صفحه کیف پول است.
- **D4 — ورودی‌های پولی به تومان.** مودال افزایش موجودی (پیش‌فرض ۱۰۰۰۰۰ و حداقل کلاینتی ۱۰۰۰۰ تومان، اکنون صادق)، فرم adjust ادمین، آستانه گروه. عدد تایپ‌شده = عدد فاکتور = موجودی.
- **D5 — پیام‌های رندرشده در بک‌اند بدون تغییر کد.** قالب‌های ایمیل/تلگرام مقدار خام را چاپ می‌کنند — با D1 خودبه‌خود تومانِ درست می‌شوند.
- **D6 — اسکریپت‌های محاسبه‌گر تومان تولید می‌کنند.** فرمول در `WebsitePlanCalculator.Source` زندگی می‌کند (seed وب‌سایت در develop حذف شده — 0cdfb4d؛ پلن دستی از `/plans` ساخته می‌شود) و بلوک یک‌باره‌ی گارد‌دار در `PricingPlan.sql` اسکریپت قدیمی هزارتومانیِ ردیف موجود را فقط با تطابق متن فرمول قدیمی جایگزین می‌کند (اسکریپت ویرایش‌شده‌ی اپراتور هرگز بازنویسی نمی‌شود)؛ تست `WebsiteScript_SeedMirrorMatchesSource` نسخه‌ی SQL را به Source پین می‌کند. ستون‌های سقف/پایه (روز/ترافیک/اتصال/پهنای‌باند) دست‌نخورده.
- **D7 — سقف `IssueTopUp` به `1..5_000_000` تومان.** حداقل سروری ۱ می‌ماند (دامنه‌ی عدد مثبت)؛ حداقل UX (۱۰٬۰۰۰) کلاینتی است. بزرگ‌ترین تراکنش واقعی ~۲ میلیون تومان در ماه است؛ ۵ میلیون برای شارژ انباشته‌ی چندماهه کافی است.
- **D8 — ستون‌ها و جمع‌های موجودی INT می‌مانند (ردِ bigint/long).** جمعِ SQL روی موجودی **خالص** است (`Amount × Direction` — اعتبار منهای بدهکاری)، نه گردش کل؛ برای خطای overflow باید موجودی خالصِ یک کیف به ~۲٫۱ میلیارد تومان برسد = ~۴۳۰ شارژ حداکثریِ ۵ میلیونیِ انباشته بدون مصرف — با تراکنس ماهانه‌ی ~۲ میلیون، افقی چند ده‌ساله. ریسک پذیرفته می‌شود: حالت مرضیِ فرضی، یک خطای 500 روی خواندنِ کیفِ همان یک کاربر است؛ در ازای آن، ریپلِ `long` روی قرارداد API و مدل‌ها انجام نمی‌شود (تصمیم مالک، ۲۰۲۶-۱۲-۰۴).

## ۳. فهرست سطوح پس از تغییر

| سطح | قبل | بعد |
|---|---|---|
| هدر، فاکتور، هزینه تمدید، کارت کاربر، تاریخچه کیف پول، صف رسیدها، لیست تمدیدها، لیست کاربران (همه از `printMoney`) | ×1000 | **۱:۱ تومان** (به‌جز لیست کاربران) |
| ستون موجودی لیست کاربران ادمین | ×1000 | **÷1000 هزار تومان + برچسب واحد + توضیح** |
| ستون ارزش تاریخچه | خام | ۱:۱ تومان از `printMoney` (فقط وقتی `Price` دارد) |
| آستانه گروه (لیست + فرم) | خام | ۱:۱ تومان از `printMoney` + برچسب «(تومان)» |
| ورودی افزایش موجودی / adjust / آستانه | خام بی‌واحد یا «هزار تومان» | **تومان** با برچسب واحد |
| ایمیل تمدید، ایمیل/تلگرام رد رسید | خام «تومان» | خام = تومانِ درست (بدون تغییر کد) |

## ۴. پیاده‌سازی

| قطعه | تغییر |
|---|---|
| `Database/LocalDatabase/PricingPlan.sql` | بلوک یک‌باره‌ی گارد‌دار refresh اسکریپت وب‌سایت (seed در develop حذف شده — پلن دستی ساخته می‌شود) |
| `Backend/Domain/Plan/WebsitePlanCalculator.cs` | فرمول تومان + توضیح Mirror جدید |
| `Backend/Application/Billing/BillingApplication.cs` | سقف `1..5_000_000` |
| `Frontend/…/money-printer.ts` | حذف ×1000؛ افزودن `printHezarToman` |
| `users.component` | `money = printHezarToman`، برچسب ستون، توضیح صفحه (فقط ادمین) |
| `groups.component` / `history.component` | آستانه و `Price` تاریخچه از `printMoney` |
| `texts/management.json` / `texts/payment.json` | برچسب‌های واحد (هزار تومان / تومان) + توضیح‌ها |

## ۵. اثر بر اسناد دیگر

- **AGENTS.md**: ردیف قاعده «Show or take a money amount» + ردیف Index.
- **Docs/00**: ردیف ۳۵.
- **Docs/19 §4**: چک پیش‌انتشار (خالی بودن جداول مالی).
- **Docs/18 §4**: ردیف‌های تست (§۷).
- **Docs/20**: عبارت «مبلغ هزارتومانی» گام ۲۲ فاز ۶ تومانی شد (D4).

## ۶. موارد عمداً دست‌نخورده

- همه‌ی ستون‌ها و جمع‌های پولی INT می‌مانند (Wallet.Amount، Invoice.TotalPrice/WalletDeduction/Payable، History.Price، UserGroup.Threshold، `GetBalance`/`GetBalances`/sweep) — تحلیل D8: سقفِ overflow با تراکنس ماهانه‌ی ~۲ میلیونی و سقف شارژ ۵ میلیونی، افقی چند ده‌ساله دارد.
- گردشدن نمایش هزارتومانی لیست کاربران به هزارِ کامل — عدد دقیق یک کلیک فاصله است (کارت کاربر/صفحه کیف پول).
- اسکریپت‌های سفارشیِ ساخته‌شده با CRUD ادمین (Docs/33) — مالک باید خودش ×1000 و re-save کند (فعلاً وجود ندارند).
- `UserModel.Balance` (decimal) — بدون تغییر.

## ۷. آزمون‌ها

| تست | می‌پوشاند |
|---|---|
| `money-printer.spec.ts` (بازنویسی) | ۱:۱ بودن `printMoney`، ÷1000 و گردی `printHezarToman`، گاردهای NaN |
| `payment.component.spec.ts` | نمایش ۱:۱ مبلغ فاکتور |
| `user-detail-modal.component.spec.ts` | موجودی ۱:۱ تومان در کارت کاربر |
| `PriceCalculatorTest` / `PlanCalculatorWarmupTest` / `PlanPurchaseTest` | فرمول وب‌سایت تومانی (۷ نقطه + warmup + merge policy + `WebsiteScript_SeedMirrorMatchesSource` پین‌شده به بلوک refresh) |
| `PlanPricingTest` / `PlanApplicationTest` (Estimateها) | قیمت‌های estimate/فاکتور تومانی |
| `BillingApplicationTest.IssueTopUp_ValueBounds` | سقف جدید ۵٬۰۰۰٬۰۰۰ (ردِ ۵٬۰۰۰٬۰۰۱) |
| `BillingApplicationTest.SettleWallet_OnBehalf…` / `PlanApplicationTest.Renewal_Action` / `PlanPricingTest.SettleWallet_DebitMatches…` | کیفِ تومانیِ پوشش‌دهنده‌ی خرید پلن + دبیت/باقیمانده |

## ۸. باز

- پاک‌سازی بلوک گارد‌دار refresh اسکریپت در `PricingPlan.sql` پس از یک انتشار (وقتی هیچ DBی اسکریپت قدیمی نداشته باشد).
