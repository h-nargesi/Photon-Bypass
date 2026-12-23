# ۳۳ — صفحهٔ مدیریت پلن خرید (CRUD ادمین)

> **English summary**: Decision record of 2026-12-04 for the admin pricing-plan catalog. **D1** — scope is the admin CRUD only: page `/plans` + API `/api/pricing-plan` (`list`/`save`/`delete`, AdminPolicy); the purchase-form plan picker landed separately as Docs/34 (a stale-account renewal picks realm **and** plan together, a regular renewal only the plan, with **cards**, not a combobox). **D2** — **no** single-active-plan-per-group guard (operator decision): several active plans per group are storable — the Docs/34 picker takes the customer's choice, and the existing «پلن خرید مشخص نشده است!» refusal only applies to a client that still sends no `PlanId` — guidance (page hint + this record), never enforcement; a pin test asserts the second active plan saves. **D3** — save-time script validation through the new `IPriceCalculator.ValidateScript`: a one-off **uncached** compile that never touches the per-plan calculator cache — the live calculator and the restart-applies rule of Docs/29 stay untouched. **D4** — `Name` and `GroupId` are create-only (like a group's code); the name matches `^[a-z][a-z0-9-]{0,31}$` and is unique in its group. **D5** — axis pairs are pre-checked with friendly Persian messages mirroring `CK_PricingPlan_*` (both-or-neither, base ≥ 1, multiple ceiling, column bounds, at least one axis). **D6** — delete guards: the website plan is undeletable; a plan quoted by an invoice is refused («غیرفعال کنید» — `Invoice.PlanId` has **no** FK, so `AnyInvoice` is the only guard); the realm rows are cleared inside the delete transaction so `FK_PricingPlanRealm_PlanId` never surfaces raw. **D7** — the realm set is a whole-set replace (`ReplaceRealms`) in the caller's open transaction; empty means «every realm». **D8** — units: traffic is bytes on the wire and **GB in the form** (Docs/24 D8), bandwidth in Mbps, the list prints traffic through `printTraffic`. **D10** (2026-12-04, same day) — a calculator tester in the plan editor: `POST /api/pricing-plan/test` (admin) runs the textarea's **draft** script through a one-off **uncached** compile (`IPriceCalculator.TestScript`, the semantics of D3 — the per-plan cache and the restart rule stay untouched) with the admin's input (eight value/state fields, empty = null, GB in the form; plan id from the row, group code resolved from the form's group) and returns the full `PlanQuote` after the same `EnsureValid` contract checks a purchase applies; error messages are the existing ones (compile / invalid output), diagnostics stay dev-only (Docs/32).

**وضعیت:** پیاده‌شده، ۲۰۲۶-۱۲-۰۴. تست‌های mock اپلیکیشن، کامپایلر و فرانت اجرا و سبز شدند (§۶)؛ تست real-DB هم با هماهنگی عملیات اجرا شد (۲۰۲۶-۱۲-۰۴: کل لایهٔ Mssql ۴۹/۴۹ سبز، شامل تست جدید این سند؛ لایهٔ Vm نیز در همان روز ۱۳۶/۱۳۶ سبز شد — VMها بعد از اجرا خاموش شدند). **تستر محاسبه‌گر (D10) هم در همان روز ۲۰۲۶-۱۲-۰۴ افزوده شد** و آیتم متناظر در `TODO.md` ریشه بسته شد.

---

## ۱. مسئله

موجودیت `PricingPlan` (Docs/29) از دیتابیس تا فرایند خرید کامل است، اما هیچ سطح ادمینی ندارد: نه endpoint لیست/ذخیره/حذف، نه صفحه. تنها راه ساخت پلن، SQL خام روی جدول بود — با ریسک مستقیمِ دور زدن CHECKها، قرارداد اسکریپت و `PlanCalculatorWarmup`.

## ۲. تصمیم‌ها

- **D1 — محدوده: فقط CRUD ادمین.** صفحهٔ `/plans` (adminGuard، lazy) + `PricingPlanController` روی `/api/pricing-plan` با `list`/`save`/`delete`، هم‌الگوی `UserGroupController`/`RealmController`. picker پلن در فرم خرید بیرون محدوده ماند و جداگانه به‌عنوان Docs/34 پیاده شد (تمدید stale انتخاب realm+پلن با هم، تمدید عادی فقط پلن، انتخاب با **کارت** نه combobox).
- **D2 — بدون گارد «یک پلن فعال در هر گروه».** تصمیم عملیات: ذخیرهٔ چند پلن فعال در یک گروه مجاز است. با لند شدن picker (Docs/34)، خرید چنین گروهی از انتخاب مشتری می‌گذرد؛ ردِ «پلن خرید مشخص نشده است!» فقط برای درخواست‌هایی می‌ماند که هنوز `PlanId` نمی‌فرستند (رفتار عمدی `PlanPurchase`) — راهنمای hint صفحه همین را می‌گوید؛ تست pin (§۶) ذخیرهٔ پلن فعال دوم را تثبیت می‌کند.
- **D3 — اعتبارسنجی اسکریپت هنگام ذخیره.** متد جدید `IPriceCalculator.ValidateScript(code)`: کامپایل یک‌باره و **بدون کش** — نه entity جدیدی در دیکشنری per-plan می‌گذارد و نه هشدار «script changed» می‌دهد؛ `GetCalculator(plan_id, code)` برای اعتبارسنجی ممنوع است (کالکولاتور قدیمی را برمی‌گرداند و لاگ خطا می‌دهد). قاعدهٔ Docs/29 («اولین اسکریپت تا restart») دست‌نخورده ماند — hint فرم: «تا ری‌استارت اعمال می‌شود».
- **D4 — `Name` و `GroupId` فقط هنگام ساخت.** مانند `Code` گروه کاربری (Docs/28): در ویرایش فیلدها در فرم read-only و در سرور نادیده گرفته می‌شوند. الگو: `^[a-z][a-z0-9-]{0,31}$` (هم‌جنس شناسهٔ گروه) + یکتایی در گروه (نگهبان UQ_PricingPlan_Group_Name قبل از خطای خام دیتابیس، ۴۰۹).
- **D5 — اعتبارسنجی محورها، پیام فارسی به‌جای خطای جدول.** هر جفت: هر دو یا هیچ‌کدام؛ پایه ≥ ۱؛ سقف ≥ پایه؛ سقف مضرب پایه؛ سقف روز ≤ ۳۲۷۶۷ و پهنای‌باند/اتصال ≤ ۲۵۵ (CK_AxisRanges)؛ حداقل یک محور (CK_SomeAxis). CHECKها روی جدول می‌مانند (دفاع دوم).
- **D6 — گاردهای حذف.** (۱) پلن `website` (constant `PricingPlanEntity.WebsiteName`) حذف‌نشدنی. (۲) `AnyInvoice(plan_id)`: `Invoice.PlanId` **FK ندارد**، پس این چک تنها نگهبان است — پلنِ در فاکتورها با پیام «به‌جای حذف، غیرفعال کنید» رد می‌شود. (۳) سطرهای `PricingPlanRealm` اول `ReplaceRealms(id, [])` و بعد حذف پلن، هر دو در یک تراکنش — `FK_PricingPlanRealm_PlanId` هرگز به‌صورت خطای خام دیده نمی‌شود. حذف آخرین پلن فعال گروه مجاز است (گروه بدون خرید می‌ماند؛ در hint ذکر شده).
- **D7 — مجموعهٔ قلمرو، جایگزینی کامل.** `ReplaceRealms(plan_id, ids)`: DELETE کامل + INSERT در تراکنشِ بازِ فراخوان؛ خالی یعنی عرضه در همهٔ realmها (Docs/29). اعتبار idها با `IRealmRepository.GetByIds`. خواندن batch: `GetRealms(ids)` یک کوئری برای کل لیست — بدون N+1.
- **D8 — واحدها.** ترافیک روی wire/DB بایت است و در فرم **GB** (تبدیل `gigabytesToBytes`/`bytesToGigabytes`، Docs/24 D8)؛ پهنای‌باند مگابیت؛ لیست ترافیک را با `printTraffic` چاپ می‌کند. مقسوم‌علیه‌بودن جفت GB همان CHECK بایتی را حفظ می‌کند (هر دو با ۲³⁰ مقیاس می‌شوند).
- **D9 — خواندن لیست.** ۳ کوئری: `GetAll()` (با اسکریپت — کاتالوگ کوچک است) + `GetRealms` + گروه‌ها؛ `CreatedTitle` شمسی با `ToPersianString`. `IsSystem = Name == WebsiteName` (هم‌الگوی گروه).
- **D10 — تستر محاسبه‌گر در ویرایشگر (۲۰۲۶-۱۲-۰۴، خواستهٔ `TODO.md` ریشه).** `POST /api/pricing-plan/test` (AdminPolicy): اسکریپتِ **پیش‌نویس textarea** با کامپایل یک‌بارهٔ **بدون کش** اجرا می‌شود — متد جدید `IPriceCalculator.TestScript` با همان Semantics `ValidateScript` (D3): هرگز `GetCalculator`/کش per-plan لمس نمی‌شود و قاعدهٔ «اولین اسکریپت تا restart» (Docs/29) دست‌نخورده می‌ماند. ورودی: هشت فیلد مقدار/وضعیت (`Users/Days/TrafficBytes/Bandwidth` + چهار `State*`) از فرم ادمین — خالی یعنی null، ترافیک GB در فرم و **بایت** روی wire (D8)؛ `PlanId` (ردیف در ویرایش، ۰ در ساخت) و `GroupCode` (resolve از `GroupId` فرم با پیام «گروه قیمت پیدا نشد!» — ساخت مثل ذخیرهٔ D1) context هستند و فقط-خواندنی نمایش داده می‌شوند. خروجی: کل `PlanQuote` با همان چک‌های قرارداد `EnsureValid` مسیر خرید — ادمین عیناً همان چیزی را می‌بیند که یک خرید واقعی می‌پذیرد یا رد می‌کند؛ پیام‌های خطا همان‌های موجودند («کامپایل نشد» / «خروجی نامعتبر») و diagnostics طبق Docs/32 فقط dev. UI: بخش تاشو زیر textarea در همان مودال؛ probe است — toast موفقیت ندارد و خطاها از پایپ‌لاین سراسری می‌آیند. رندر نتیجه: پول با `printMoney`، ترافیک با `printTraffic` و **اعداد خالص محورها (روز/اتصال/پهنای‌باند) با ارقام فارسی** (Docs/37: محور burst بعد از پهنای‌باند — عدد با همان پرینتر، null برچسب «بدون burst» — کلیدهای `tester.bandwidth-burst`/`no-burst`) (`fa-IR`، هم‌راستا با دو پرینتر دیگر — interpolation خام انگولار رقم لاتین می‌دهد)؛ هر محور null «نامحدود» چاپ می‌شود و ردیف‌ها همان شبکهٔ `spec-list` باکس دسترسی مدال جزئیات کاربر را دارند (ستون برچسب + یک ستون مقدار تراز — `.ltr-end`؛ شبکه از scss محلی مدال به `_custom.scss` سراسری ارتقا یافت).

> **Amended by [Docs/50](50-sequential-renewal.md) D4/D12 — implemented 2026-12-23 (D5 still waits for the finance session):** the tester lost its four `State*` inputs (D10 above); a fully unlimited quote fails the save and the tester through `EnsureValid`.

## ۳. پیاده‌سازی

| قطعه | تغییر |
|---|---|
| `IPriceCalculator` / `PriceCalculator` | `ValidateScript(code)` → `Compile(code)` بدون کش |
| `IPricingPlanRepository` / `PricingPlanRepository` | `GetById`، `GetRealms` (batch، کلاس ردیف خصوصی)، `ReplaceRealms` (DELETE+INSERT در تراکنش فراخوان)، `AnyInvoice` (EXISTS روی Invoice) |
| `PricingPlanApplication` (`Application/Management`) | `GetList`/`Save`/`Delete` + `RequireAdmin` (هم‌الگوی `UserGroupApplication`)؛ ذخیره = اعتبارسنجی‌ها → `BeginTransaction` → `Save` + `ReplaceRealms` → `Commit` (rollback در catch) |
| مدل‌ها | `Application/Management/Model/PricingPlanModels.cs` (`PricingPlanRowModel`/`SavePricingPlanModel`)؛ `Portal/Requests/DeletePricingPlanRequest` |
| `ServiceFactory` (Application) | `AddLazyTransient<IPricingPlanApplication, PricingPlanApplication>()` |
| `PricingPlanController` (Portal) | `/api/pricing-plan` — `list`/`save`/`delete`، هر اکشن `AdminPolicy` + `LoadJobContextAsync` |
| moq | `PricingPlanRepositoryMoq`: ستاپ‌های جدید + `Invoiced` (هش‌ست قابل‌تنظیم برای گارد حذف) + `Save`/`Delete` روی `Data`/`Realms` |
| فرانت | `PRICING_PLAN_API_URL`؛ مسیر lazy `/plans` (adminGuard)؛ آیتم منوی ادمین (icon `cilTags`)؛ `management/plans` (service + component + template: جدول، مودال ساخت/ویرایش، مودال تأیید حذف)؛ متن‌های `management.plans.*` و `global.header.navbar.plans` |
| تستر محاسبه‌گر (D10) | `IPriceCalculator`/`PriceCalculator`: `TestScript(code, input)` → `Run(Compile(code), input.PlanId, input)`؛ `Run` مشترکِ `CalculatePackage` و `TestScript` (compute + null-check + `EnsureValid` + stamp). `PricingPlanApplication`: `Test(TestPricingPlanModel)` → `ApiResult<PlanQuote>` (RequireAdmin، resolve گروه، ساخت `PlanCalcInput`). مدل `TestPricingPlanModel` در `PricingPlanModels.cs`. کنترلر: `POST /api/pricing-plan/test`. فرانت: `plans.service.test()` (بدون toast موفقیت — `ShowMessageCase.errors`)، state و `run_test()` در `plans.component` (۸ ورودی string، تبدیل با `axis`/`gigabytes_axis`)، بخش تاشو در template با نتیجهٔ پنج‌محوری (`printMoney`/`printTraffic`/«نامحدود»)، متن‌های `management.plans.tester.*` |

## ۴. موارد عمداً دست‌نخورده

- فرم‌های خرید مشتری (تمدید/اکانت جدید) — در این تغییر دست نخوردند؛ picker آن‌ها جداگانه با Docs/34 پیاده شد.
- seed و mirrorهای اسکریپت website (`PricingPlan.sql` + `WebsitePlanCalculator.Source`) — صفحهٔ جدید فقط می‌خواند/می‌نویسد، seed را تغییر نمی‌دهد.
- `GetForPurchase`/`GetForQuote` (مسیر نقل‌قول) و `PlanCalculatorWarmup` — بدون تغییر.
- شِمای دیتابیس — هیچ تغییری؛ migration جدیدی وجود ندارد.

## ۵. اثر بر اسناد دیگر

- **Docs/08**: چهار endpoint جدید `/api/pricing-plan/*` (سه‌تای CRUD + `test`).
- **Docs/12**: CRUD پلن از باز به پیاده‌شده؛ picker هم بعداً با Docs/34 بسته شد.
- **Docs/18 §4**: ردیف‌های ماتریس (§۶).
- **Docs/29**: §«قرارداد محاسبه‌گر» — وعدهٔ «اعتبارسنجی هنگام ذخیره» با D3 اینجا محقق شد؛ قاعدهٔ restart پابرجا.
- **Docs/32 (مدیریت پیام خطاها)**: همهٔ پیام‌های این تغییر از همان مدل دوسطحی پیروی می‌کنند — هر خطای کاربر یک `UserException` با پیام فارسی امن در آرگومان اول و جزئیات فنی صرفاً dev در `detail` (جزئیات انگلیسی‌اند، حتی نام محور)، بدون کلاس «خطای ادمین» جدا؛ toast موفقیت/خطا از `ApiResult.message` می‌آید (پایپ‌لاین سراسری)، پس هیچ کلید ترجمهٔ پیام در فرانت اضافه نشد و کلیدهای مردهٔ `messages.saved/deleted` از متن‌های این صفحه حذف شدند. تستر (D10) هم همین مدل را نگه داشت: هیچ پیام جدیدی ندارد.
- **AGENTS.md**: مدخل نقطهٔ شروع/گیره‌های شناخته‌شدهٔ ایده ۱ به‌روز شد.
- **`TODO.md` ریشه**: آیتم «تست در صفحه پلنها برای نتیجه قیمت» با D10 بسته شد.
- **شمارهٔ سند**: این رکورد در ابتدا به‌عنوان Docs/32 ثبت شد؛ پس از merge شاخهٔ develop (که سند مدیریت پیام خطاها را با همین شماره آورد) به **Docs/33** شماره‌گذاری مجدد شد و همهٔ ارجاع‌ها اصلاح شدند.

## ۶. آزمون‌ها

| تست | می‌پوشاند | لایه |
|---|---|---|
| `PricingPlanApplicationTest` (۲۱ تست + ۳ تست تستر) | پیام‌های اعتبارسنجی (نام/تکرار/گروه/محورها/قلمرو/اسکریپت)، ذخیرهٔ پلن فعال دوم (pin بدون گارد)، ویرایش فقط ستون‌های مجاز، گاردهای حذف، غیرادمین ۴۰۳؛ تستر D10: نقل‌قول پیش‌نویس با `GroupCode`ِ resolve‌شده از گروه فرم + stamp `PlanId`، کد خالی/گروه نامعلوم رد، غیرادمین ۴۰۳ | mock |
| `PriceCalculatorTest` (۳ تست جدید + ۴ تست تستر) | `ValidateScript`: اسکریپت سالم می‌گذرد، کد خراب UserException با diagnostics، و **کش per-plan دست‌نخورده می‌ماند**؛ `TestScript`: خروجی کامل + stamp `PlanId` از ورودی، خروجی خارج از قرارداد، کد خراب، و کش per-plan دست‌نخورده (قرینهٔ تست `ValidateScript`) | mock |
| `PricingPlanRepositoryTest` (تست جدید) | `GetRealms` فقط ردیف‌های پرسیده، `ReplaceRealms` جایگزینی کامل + rollback، `AnyInvoice` دو طرف، حذف بعد از پاک‌کردن قلمروها بدون خطای FK | real-DB (Vm/Mssql) — اجرا با هماهنگی عملیات |
| `plans.component.spec.ts` (۶ تست + ۶ تست تستر) | لیست + بج سیستمی، پیش‌پر کردن GB/قلمروها در ویرایش، body ذخیره با تبدیل GB→بایت، رد شدن ذخیره (خطای business مسیر exception دوی مستند Docs/32): مودال باز می‌ماند و reload نمی‌شود، حذف دومرحله‌ای، حذف‌نشدنیِ website؛ تستر D10: body دقیق تست (GB→بایت، nullهای خالی، `planId` ۰ در ساخت و id ردیف در ویرایش)، رندر «نامحدود» برای محور null و **ارقام فارسی برای عدد خالص** (۴۵ نه 45)، پاک‌شدن پنل نتیجه در خطای ۴۰۰، و **تحمل NumberValueAccessor** — ورودی `type=number` پس از تایپ واقعی عدد می‌دهد نه رشته؛ `axis` هر دو شکل را می‌پذیرد (رفع خطای `field.trim is not a function` در اولین اجرای مرورگری — همان باگ پنهان در مسیر ذخیرهٔ فرم) و یک تست DOM واقعی (تایپ در `#test-users` → dispatch `input` → payload) همان مسیر value accessor را پین می‌کند | فرانت |
| `default-header.component.spec.ts` | لینک `/plans`: ادمین می‌بیند، مدیر نه | فرانت |
