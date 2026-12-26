# 44 — خرید اول ازطرف: فرم new-account برای target خارجی

> **English summary**: Decision record for the on-behalf first purchase (`Archive/todo-done.md` — «دسترسی ساختن اکانت جدید باید روی actor بررسی شود»): the renewal
> form's new-account mode opens for a foreign target when the acting user may create — the UI gate is the
> derived `isManager` flag (an admin included; a manager serves its dependents, Docs/40 D5) plus the
> global-freeze exemption of the admin, and the target must carry a prefix (D2). The purchase endpoints
> themselves were already actor-gated and target-aware (`new-account`/`estimate`/`plans` accept `target`,
> Docs/40/42) — the gap was purely the UI: the form was deliberately self-only (Docs/42 D8) and the
> target's prefix never reached it. Two additive backend supports land with the flow (D3/D4): the
> targetArea wire carries each target's `accountPrefix`, and `GET /api/plan/suggest-username?target=`
> bases the suggestion on the on-behalf owner's prefix. The payer, the D11 floor and the payment view
> follow the existing on-behalf renewal semantics unchanged (D5). Implemented 2026-12-09.

منبع: قلمِ «دسترسی ساختن اکانت جدید باید روی actor بررسی شود» در `Archive/todo-done.md` (کامیت `94dbfad`) + بررسی همان روز (گیت‌های بک‌اند از Docs/40 D5 و Docs/42
از ۲۰۲۶-۱۲-۰۷ actor-محور و کامل بودند؛ شکاف، نبودِ جریان UI بود). سند اجرا:
plan `.kilo/plans/1796801768152-onbehalf-new-account-flow.md`.

## ۱. زمینه — چرا

قلمِ «دسترسی ساختن اکانت جدید باید روی actor بررسی شود» در `Archive/todo-done.md`: «دسترسی ساختن اکانت جدید باید روی actor بررسی شود و نه روی target. الان با ادمین نمی‌توان
برای شخص دیگری اکانت جدید ساخت.» بررسی: دسترسی (نردبان Docs/40 D5 + کلید سراسری Docs/42 D10) از قبل
روی actor است و مسیر خرید ازطرف در بک‌اند کامل و تست‌شده؛ آنچه نبود **جریان UI** بود — فرم خرید اول
عمداً self-only ساخته شده بود (Docs/42 D8) و پیشوندِ هدف هیچ‌جا به فرم نمی‌رسید (مدل `Target` فقط
username/fullname/email داشت؛ مودال ادمین پیشوندِ ردیف لیست را دور می‌ریخت) و `suggest-username`
پارامتر target نداشت.

دامنه با تصمیم مالک (۲۰۲۶-۱۲-۰۹): **ادمین + مدیر** — مسیر مدیر-برای-وابسته هم طراحیِ مستند است
(Docs/40 D5 «وابسته را مدیرش یا ادمین سرو می‌کند»؛ Docs/42 D10).

## ۲. تصمیم‌ها

### D1 — گیت UI از بولی‌های مشتق، نه بازپیاده‌ی نردبان ✅

شاخهٔ self (بدون target) همان `canCreateAccount` می‌ماند (نردبان + پیشوندِ خود — خرید خودش). شاخهٔ
ازطرف (target خارجی): `isManager` (بولی مشتق `Type ≥ Manager` — ادمین را هم می‌پوشاند) **و** فریز
سراسری `(allowNewAccount || isAdmin)` — آینهٔ `EnsureNewAccountsAllowed` بک‌اند. AccountCreatorِ لخت
از UI اصلاً به target خارجی نمی‌رسد (targetArea ندارد)، پس `isManager` دقیقاً مجموعهٔ
قابل‌انتخاب است؛ بک‌اند همچنان D5 کامل (`EnsureCanCreateAccount(actor)`).

### D2 — شرط سومِ ازطرف: پیشوندِ target ✅

فرم فقط وقتی باز می‌شود که **target** پیشوند داشته باشد (پایهٔ یوزرنیمِ صادرشده). بدون پیشوند: فرم
بسته و به‌جای پیام خام «این کاربر اکانت VPN ندارد.»، راهنمای عملی
«برای ساخت اکانت جدید برای این کاربر، ابتدا ادمین باید برای او پیشوند اکانت تعیین کند.»
(`c-callout` الگوی Docs/38) — با گیت `targetPrefixMissing` که فقط وقتی پیشوند *تنها* مانع است رندر
می‌شود (فریز روشن = پیام معمولی، بدون hint). گیت پیشوندِ مالک در بک‌اند دست‌نخورده (Docs/42 D2).

### D3 — `TargetModel.AccountPrefix` روی wire ✅

پیشوندِ هر target به payload لاگین و get-user اضافه شد (`accountPrefix`، nullable — افزایشی). مسیر
مدیر (targetArea از get-user) و هر `Target` دیگر از همین منبع تغذیه می‌شوند؛ مودال انتخاب target
ادمین ردیف‌های جست‌وجا را نگه می‌دارد (`admin_rows`) و پیشوند ردیف را موقع `setExternalTarget` پاس
می‌دهد (ردیف لیست کاربران از قبل `accountPrefix` داشت — Docs/42 D8). توجه: target خارجیِ ادمین بعد
از reload به self برمی‌گردد (رفتار موجود `setTraget`) — پیشوندِ کهنه در سهم باگ بک‌اند نمی‌ماند
(`EnsureAccountPrefix` در صدور رد می‌کند).

### D4 — `suggest-username?target=` ✅

`GET /api/plan/suggest-username?target=` — گیت‌ها همان NewAccount به‌ترتیب Docs/42 D2 روی actor
(نردبان → کلید سراسری با معافیت ادمین) و بعد مالک (`target ?? actor`) → `EnsureAccountPrefix(owner)`
→ پیشنهاد بر پایهٔ پیشوند مالک. فرانت `plans`/`estimate`/`new-account` خرید اول هم `target`
می‌فرستند (بدونUndefined مسیر self را همان‌طور خالی نگه می‌دارد — Docs/34 D3: تخمین = خرید).

### D5 — مسیر پول بدون تغییر ✅

payer طبق ماتریس Docs/40 D3 (وابستهٔ دارای مدیر → کیف مدیر؛ بقیه → خودِ target؛ actor غیرادمین همیشه
کیف خودش)، کف D11 روی همان payer، و بعد از خرید، صفحهٔ پرداخت در نمای payer باز می‌شود
(`/payment?invoice&target=payer`) — همان رفتار تمدیدِ ازطرف موجود. یعنی خرید برای targetِ زیرِ کفِ
گروهش، حتی توسط ادمین، رد می‌شود (طراحی مستند).

## ۳. رابط‌ها و داده

- `GET /api/plan/suggest-username?target={username}` — جدید (پارامتر اختیاری؛ بدون آن رفتار قبلی).
- `TargetModel` (+ login/get-user): `AccountPrefix VARCHAR(18) NULL` سیم می‌رود (camelCase
  `accountPrefix`).
- فرانت: `Target.accountPrefix?`، `RenewalRequest.target?` (مدل estimate)،
  `renewal.service.plans/suggestUsername(target?)`، `renewal.component` — `onBehalfTarget`/گیت
  D1–D2/prepend هدف/payloadهای target، `user-selector-modal`/`users.actOnBehalf` پاس‌دادن پیشوند.
- i18n: `renewal.labels.prefix-missing` (renewal.json).

## ۴. تست‌ها

unit بک‌اند: `PlanApplicationTest.SuggestUsername_TargetMatrix` (گیت actor / پیشوند مالک / پایهٔ
پیشنهاد / معافیت ادمین از فریز)، targetArea prefix در `AuthAppTest.CheckUserPassword_WithTargetArea`
و `AccountAppTest.GetUser_ValidUser`. سناریو HTTP: نیمهٔ وعده‌داده‌شدهٔ
`PayerSeparationTest.NewAccount_AnAccountCreatorBuysForItself_AnAdminBuysForADependent` (ادمین + target
دارای پیشوند → فاکتور روی payer، اکشن `n|{vpn}t|{owner}o|{realm}r`، تحویل بعد از تسویه). فرانت:
`renewal.component.spec` — خرید ازطرفِ ادمین (payloadهای target، prepend هدف، navigate به نمای payer)،
hint بی‌پیشوندی، فریز (ادمین باز / مدیر بسته)، `user-selector-modal.component.spec` — عبور پیشوندِ
ردیف. ردیف‌ها در Docs/18 §4.

## ۵. باز

- کارت «خرید اکانت جدید» داشبورد برای target خارجی — خارج از دامنه باقی می‌ماند
  (`offersFirstPurchase` فقط self).
- میانبر «ساخت اکانت» در منوی ⋮ صفحهٔ users (discoverability) — تصمیم محصولی بعدی.
- تا صدور تسویه، فاکتورِ معلق روی target می‌ماند (سیاست انقضای فاکتور معلق — TODO جدا، Docs/34 «باز»).
