# ۳۳ — صفحهٔ مدیریت پلن خرید (CRUD ادمین)

> **English summary**: Decision record of 2026-12-04 for the admin pricing-plan catalog. **D1** — scope is the admin CRUD only: page `/plans` + API `/api/pricing-plan` (`list`/`save`/`delete`, AdminPolicy); the purchase-form plan picker landed separately as Docs/34 (a stale-account renewal picks realm **and** plan together, a regular renewal only the plan, with **cards**, not a combobox). **D2** — **no** single-active-plan-per-group guard (operator decision): several active plans per group are storable — the Docs/34 picker takes the customer's choice, and the existing «پلن خرید مشخص نشده است!» refusal only applies to a client that still sends no `PlanId` — guidance (page hint + this record), never enforcement; a pin test asserts the second active plan saves. **D3** — save-time script validation through the new `IPriceCalculator.ValidateScript`: a one-off **uncached** compile that never touches the per-plan calculator cache — the live calculator and the restart-applies rule of Docs/29 stay untouched. **D4** — `Name` and `GroupId` are create-only (like a group's code); the name matches `^[a-z][a-z0-9-]{0,31}$` and is unique in its group. **D5** — axis pairs are pre-checked with friendly Persian messages mirroring `CK_PricingPlan_*` (both-or-neither, base ≥ 1, multiple ceiling, column bounds, at least one axis). **D6** — delete guards: the website plan is undeletable; a plan quoted by an invoice is refused («غیرفعال کنید» — `Invoice.PlanId` has **no** FK, so `AnyInvoice` is the only guard); the realm rows are cleared inside the delete transaction so `FK_PricingPlanRealm_PlanId` never surfaces raw. **D7** — the realm set is a whole-set replace (`ReplaceRealms`) in the caller's open transaction; empty means «every realm». **D8** — units: traffic is bytes on the wire and **GB in the form** (Docs/24 D8), bandwidth in Mbps, the list prints traffic through `printTraffic`.

**وضعیت:** پیاده‌شده، ۲۰۲۶-۱۲-۰۴. تست‌های mock اپلیکیشن، کامپایلر و فرانت اجرا و سبز شدند (§۶)؛ تست real-DB هم با هماهنگی عملیات اجرا شد (۲۰۲۶-۱۲-۰۴: کل لایهٔ Mssql ۴۹/۴۹ سبز، شامل تست جدید این سند؛ لایهٔ Vm نیز در همان روز ۱۳۶/۱۳۶ سبز شد — VMها بعد از اجرا خاموش شدند).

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

## ۴. موارد عمداً دست‌نخورده

- فرم‌های خرید مشتری (تمدید/اکانت جدید) — در این تغییر دست نخوردند؛ picker آن‌ها جداگانه با Docs/34 پیاده شد.
- seed و mirrorهای اسکریپت website (`PricingPlan.sql` + `WebsitePlanCalculator.Source`) — صفحهٔ جدید فقط می‌خواند/می‌نویسد، seed را تغییر نمی‌دهد.
- `GetForPurchase`/`GetForQuote` (مسیر نقل‌قول) و `PlanCalculatorWarmup` — بدون تغییر.
- شِمای دیتابیس — هیچ تغییری؛ migration جدیدی وجود ندارد.

## ۵. اثر بر اسناد دیگر

- **Docs/08**: سه endpoint جدید `/api/pricing-plan/*`.
- **Docs/12**: CRUD پلن از باز به پیاده‌شده؛ picker هم بعداً با Docs/34 بسته شد.
- **Docs/18 §4**: ردیف‌های ماتریس (§۶).
- **Docs/29**: §«قرارداد محاسبه‌گر» — وعدهٔ «اعتبارسنجی هنگام ذخیره» با D3 اینجا محقق شد؛ قاعدهٔ restart پابرجا.
- **Docs/32 (مدیریت پیام خطاها)**: همهٔ پیام‌های این تغییر از همان مدل دوسطحی پیروی می‌کنند — هر خطای کاربر یک `UserException` با پیام فارسی امن در آرگومان اول و جزئیات فنی صرفاً dev در `detail` (جزئیات انگلیسی‌اند، حتی نام محور)، بدون کلاس «خطای ادمین» جدا؛ toast موفقیت/خطا از `ApiResult.message` می‌آید (پایپ‌لاین سراسری)، پس هیچ کلید ترجمهٔ پیام در فرانت اضافه نشد و کلیدهای مردهٔ `messages.saved/deleted` از متن‌های این صفحه حذف شدند.
- **AGENTS.md**: مدخل نقطهٔ شروع/گیره‌های شناخته‌شدهٔ ایده ۱ به‌روز شد.
- **شمارهٔ سند**: این رکورد در ابتدا به‌عنوان Docs/32 ثبت شد؛ پس از merge شاخهٔ develop (که سند مدیریت پیام خطاها را با همین شماره آورد) به **Docs/33** شماره‌گذاری مجدد شد و همهٔ ارجاع‌ها اصلاح شدند.

## ۶. آزمون‌ها

| تست | می‌پوشاند | لایه |
|---|---|---|
| `PricingPlanApplicationTest` (۲۱ تست) | پیام‌های اعتبارسنجی (نام/تکرار/گروه/محورها/قلمرو/اسکریپت)، ذخیرهٔ پلن فعال دوم (pin بدون گارد)، ویرایش فقط ستون‌های مجاز، گاردهای حذف، غیرادمین ۴۰۳ | mock |
| `PriceCalculatorTest` (۳ تست جدید) | `ValidateScript`: اسکریپت سالم می‌گذرد، کد خراب UserException با diagnostics، و **کش per-plan دست‌نخورده می‌ماند** | mock |
| `PricingPlanRepositoryTest` (تست جدید) | `GetRealms` فقط ردیف‌های پرسیده، `ReplaceRealms` جایگزینی کامل + rollback، `AnyInvoice` دو طرف، حذف بعد از پاک‌کردن قلمروها بدون خطای FK | real-DB (Vm/Mssql) — اجرا با هماهنگی عملیات |
| `plans.component.spec.ts` (۶ تست) | لیست + بج سیستمی، پیش‌پر کردن GB/قلمروها در ویرایش، body ذخیره با تبدیل GB→بایت، رد شدن ذخیره (خطای business مسیر exception دوی مستند Docs/32): مودال باز می‌ماند و reload نمی‌شود، حذف دومرحله‌ای، حذف‌نشدنیِ website | فرانت |
| `default-header.component.spec.ts` | لینک `/plans`: ادمین می‌بیند، مدیر نه | فرانت |
