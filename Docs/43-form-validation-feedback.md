# 43 — اعتبارسنجی موبایل/ایمیل فرم‌ها + رفع ردِ بی‌صدای ثبت/ویرایش کاربر: تصمیمات

> **English summary**: Decision record for the shared mobile/email form validation and the
> silent-refusal fix of the user create/edit flows (root TODO.md:29). D1: one shared
> `MobileValidators` — the client validates the **same strict backend pattern**
> `^(\+\d{2}|0)\d{10}$` (`AccountBusiness.MobileNumberPattern`) and normalizes
> Persian (U+06F0..) / Arabic-Indic (U+0660..) digits and pasted separators to ASCII
> (JS `\d` is ASCII-only, so a Persian-digit number failed every pattern **invisibly**);
> normalization runs on the field's blur and at the top of every submit — never during
> typing. D2 (the reported bug): the create-user modal's mobile field was the only
> validated field **without a `<c-form-feedback>`** — a non-conforming number refused
> the submit with no request and no message; it now carries feedback and
> `has-validation` like its siblings. D3: the user card — the save button gates on
> `canSave` (includes `form.valid`) and the feedback rendered only after
> `touched || submitted`, so a row patched with non-conforming stored data (migrated
> values) sat with a dead button and no explanation; after the patch the invalid form
> gets `markAllAsTouched()` so the field feedback is visible from the moment the card
> opens (touched ≠ dirty — the `canSave` gate is unchanged; the backend rejects the
> whole edit anyway, so fixing the field first mirrors the domain). D4: email is no
> longer unconditionally `required` on the client — the group validator
> `MobileValidators.emailOrMobile` mirrors the backend rule «ایمیل یا موبایل»
> (`AccountBusiness.SetFromModel`) in all three profile forms (create-user modal, user
> card, register page); mobile-only sign-up is now possible on the wire (the backend
> `Register` path was already safe: the welcome email is conditional and best-effort,
> recovery takes emailMobile). D5: every next-only subscribe of the users area gained
> an `error` handler that resets `busy`/`saving` — a pipeline error (the message-handler
> chain is *after* `HttpClientHandler`'s `catchError`, which only covers HTTP errors)
> used to leave the flags stuck `true` and every button disabled. D6 (the same-day
> second report): the card lifecycle — **closing the card is an abandon**: the
> `visible` input setter discards the unsaved edits and returns the form to the
> stored profile, so a draft never survives a close/reopen; and the `row` setter
> resets unconditionally when the **username changes** — the keep-edits rule now
> serves only a refresh of the same row (the list reloading under an open card).
> Without D6 an edited-but-unsaved draft leaked into the next user's card (the
> setter skipped the reset for a dirty form). Shared feedback keys:
> `global.validations.mobile` / `global.validations.email-or-mobile`. Backend: no
> change. Implemented 2026-12-11 on the `glow-piper` worktree (D6 in the same
> day's second session).

منبع: `TODO.md` ردیف ۲۹ («ویرایش و ثبت کاربر جدید انجام نمی‌شود! … هیچ درخواستی به بک
ارسال نمی‌شود» — ثبت ۲۰۲۶-۱۲-۱۱) + ردیف ۵۹ (اعتبارسنجی فرمت‌ها هنگام ورود در ثبت‌نام) +
گزارش دوم همان روز (نشت ویرایش ذخیره‌نشده به کارت کاربر دیگر بعد از بستن/بازکردن — D6).
تحلیل ریشه و پلن: plan
`.kilo/plans/1796985268802-user-form-validation-silent-refusal.md`. پیاده‌سازی:
۲۰۲۶-۱۲-۱۱.

## ۱. زمینه — چرا

گزارش مالک: بعد از زدن دکمهٔ «ثبت» در مودال «کاربر جدید» (و «ذخیره» در کارت ویرایش)
هیچ درخواستی به بک نمی‌رسد. ردیابی ایستا نشان داد سیم‌کشی هر دو مسیر سالم است
(کنترلرها، سرویس‌ها، specs مسیر TS را پوشش می‌دهند) — درخواست را **گاردهای
اعتبارسنجی سمت کلاینت** می‌خورند و دو مسیر رد شدن **کاملاً بی‌صدا** بودند:

- مودال create: فیلد موبایلِ اعتبارسنجی‌شده، تنها فیلد بدون المان feedback بود؛ الگوی
  `^\+?\d+$` ارقام فارسی (JS `\d` فقط ASCII است) و فرمت‌های paste شده را رد می‌کرد
  بدون هیچ قرمزی.
- کارت ویرایش: دکمهٔ ذخیره `[disabled]="!canSave"` است و feedback فقط بعد از
  `submitted || touched` رندر می‌شود؛ رکوردِ دارای موبایل/ایمیل غیرمطبوع (دادهٔ
  مهاجرت‌شده) → فرم از لحظهٔ باز شدن invalid، دکمهٔ مرده، بدون توضیح.
- ضمناً هر سه فرم پروفایل ایمیل را بی‌قیدوشرط `required` کرده بودند در حالی که
  قاعدهٔ بک «ایمیل **یا** موبایل» است — کاربرِ فقط-موبایلیِ مجاز در بک، از UI هرگز
  قابل ذخیره/ساخت نبود.
- و همهٔ subscribeهای این ناحیه فقط `next` داشتند: خطای pipeline (بعد از
  `catchError` لایهٔ HTTP) پرچم `busy` را برای همیشه true می‌گذاشت و همهٔ دکمه‌ها
  قفل می‌شدند.

## ۲. تصمیم‌ها

### D1 — validator مشترک موبایل: الگوی سخت بک + نرمال‌سازی ✅

`MobileValidators` در `@services/validators` (کنار `PasswordValidators`): الگوی
`^(\+\d{2}|0)\d{10}$` — عین `AccountBusiness.MobileNumberPattern` — به‌عنوان تنها شکل
موبایل در همهٔ فرم‌های پروفایل (create، کارت ویرایش، ثبت‌نام). تابع `normalize`
ارقام فارسی/عربی و جداکننده‌های paste (فاصله، خط تیره، پرانتز) را به ASCII می‌برد؛
`normalizeControl` آن را در **blur فیلد و ابتدای submit** اعمال می‌کند (هرگز حین
تایپ — با caret دعوا نمی‌شود) و idempotent است. تبدیل پیشوندِ `0` به `+98` همان‌جا
می‌ماند که بود: بک‌اند (`SetFromModel`). یوزرنیم نرمال‌سازی نمی‌گیرد (لاتین-تنها به
حکم الگو).

### D2 — پایان ردِ بی‌صدای مودال create ✅

input-group موبایل مودال «کاربر جدید» `has-validation` و `<c-form-feedback>` گرفت
(برابری با username/password/email) و پیام اختصاصی `global.validations.mobile`. حالا
هر رد شدن، متن قرمزِ خودش را دارد؛ این رگرسیون‌تستِ اصلیِ TODO:29 است
(`users.component.spec.ts`).

### D3 — کارت ویرایش: دکمهٔ disabled می‌ماند، feedback از لحظهٔ باز شدن ✅

الگوی «صداقت با canSave» نگه داشته شد: دکمه disabled است، ولی بعد از patch فرم، اگر
فرم invalid است `markAllAsTouched()` صدا می‌شود تا feedback فیلدِ مقصر همان لحظهٔ باز
شدن دیده شود (touched ≠ dirty — گیت `canSave` دست‌نخورده). اپراتور مقصر را می‌بیند و
با اصلاحش ذخیره باز می‌شود. بک‌اند به‌هرحال کل ویرایش را به‌خاطر همان فیلد رد می‌کند
(`SetFromModel`) — آینهٔ قاعدهٔ دامنه.

### D4 — «ایمیل یا موبایل» در هر سه فرم ✅

group-validator مشترک `MobileValidators.emailOrMobile` (به الگوی موجود
`PasswordValidators.confirmPassword` که روی کنترل خواهر خطا می‌گذارد): وقتی هر دو خالی‌اند
خطا روی کنترل email می‌نشیند (feedback زیر همان فیلد) و با پر شدن هرکدام پاک می‌شود؛
فقط کلید خودش را مدیریت می‌کند و خطاهای دیگر (مثل `Validators.email`) را خراب نمی‌کند.
اعمال در مودال create، کارت ویرایش **و** صفحهٔ ثبت‌نام (تصمیم مالک) — ثبت‌نامِ
فقط-موبایلی روی wire ممکن شد؛ مسیر `Register` بک از قبل امن بود (ایمیل خوش‌آمد مشروط
و best-effort، بازیابی از طریق emailMobile).

### D5 — سخت‌سازی پرچم‌های busy/saving ✅

هر subscribeٔ ناحیهٔ users (create، set-password، set-type، set-owner، set-prefix،
set-group، set-status، set-account-status در `users.component.ts`؛ `save` در کارت)
شکل object گرفت با `error` که پرچم را reset و خطا را console می‌کند. خطاهای HTTP از
قبل به نتیجهٔ در-band تبدیل می‌شوند (`HttpClientHandler.errorHandler`)؛ این گارد
مخصوص خطای pipeline (زنجیرهٔ message-handler) است که قبلاً دکمه‌ها را برای همیشه قفل
می‌کرد.

### D6 — چرخهٔ حیات کارت: بستن = دورانداختن پیش‌نویس، تعویض کاربر = شروع تازه ✅

گزارش دوم همان روز: «بعد از ویرایش نام، اگر مدال را ببندی و دوباره باز کنی، همان نامِ
ویرایش‌شده برای کاربر دیگر وجود دارد» — ریشه: `row` setter فقط با فرمِ pristine
ریست می‌کرد؛ قاعدهٔ «نگه‌داشتن ویرایش‌های ذخیره‌نشده» برای رفرشِ لیستِ زیر کارتِ باز
طراحی شده بود ولی ناخواسته در **بستن کارت** (پیش‌نویس می‌ماند) و **تعویض کاربر** می‌ماند و
پیش‌نویسِ کاربر A در کارتِ کاربر B ظاهر می‌شد. اصلاح:

- **setter ورودی `visible`**: هر بستنی (dismiss کاربر یا بستن برنامه‌ای توسط پدر)
  `discard()` را صدا می‌کند — فرم به پروفایلِ ذخیرهٔ همان ردیف برمی‌گردد و pristine
  می‌شود؛ بازکردنِ بعدی همیشه از دادهٔ تازه شروع می‌شود (همان ردیفِ شیءِ یکسان حتی
  `row` input را دوباره شلیک نمی‌کند، پس این reset همان چیزی است که reopen نشان
  می‌دهد).
- **`row` setter**: اگر username عوض شد، **بی‌قیدوشرط** ریست می‌کند (حتی با فرم dirty) —
  قاعدهٔ نگه‌داشتن ویرایش فقط برای همان ردیف (رفرشِ لیست زیر کارت باز، مثلاً بعد از
  toggle اکانت یا ذخیره) برقرار است.

رگرسیون‌تست‌ها: «closing the card discards the unsaved edits»، «switching to another
user under an open card resets to that user's profile» و پین DOM-level «typing in
the name field marks the form dirty and enables the save button» (مسیر واقعی
value-accessor، نه `setValue` مستقیم — همان چیزی که گزارش «دکمه فعال نمی‌شود» را
پوشش می‌دهد: با دادهٔ تماسِ سالم دکمه فعال می‌شود؛ اگر فعال نشد، فرم invalid است و
feedback قرمزِ D3 دلیلش را نشان می‌دهد).

## ۳. پیامدها

- **wire contract**: بدون تغییر — همان `CreateUserModel`/`FullUserModel`؛ فقط مقدار
  موبایل حالا همیشه شکل نرمال می‌رسد و بک فرم تکراری نمی‌گیرد.
- **بک‌اند**: هیچ تغییری لازم نشد؛ الگوها از قبل یکتا بودند و این تغییر فقط کلاینت
  را به آن‌ها نزدیک کرد.
- **دادهٔ موجود**: رکوردهای با موبایل غیرمطبوع در کارت ویرایش، از حالا همان اول
  feedback قرمز می‌گیرند؛ اپراتور یک‌بار اصلاح می‌کند و `SetFromModel` مقدار تمیز
  را ذخیره می‌کند.
- **کلیدهای ترجمه**: دو کلید عمومی جدید در `public/texts/global.json` —
  `validations.mobile` و `validations.email-or-mobile` — به‌عنوان تنها منبع پیام
  موبایل/جفت در هر سه فرم.

## ۴. آیتم‌های باز

- هیچ‌کدام از این سند. (باقی‌مانده‌های هم‌خانواده: toast عمومی روی submit ردشده
  عمداً کنار گذاشته شد — feedback فیلدی کافی است؛ اختلاف طول یوزرنیم فرانت (۳۲) و بک
  (۱۸) ردهٔ «بک رد می‌کند» است نه بی‌صدا، اصلاح جداگانه اگر خواسته شود.)
