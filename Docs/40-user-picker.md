# 40 — انتخاب کاربر با جستجو (user picker): تصمیمات

> **English summary**: Decision record for the searchable panel-user picker. CoreUI ships no
> autocomplete/typeahead component (`cSelect` is a styled native `<select>`), so the picker is
> Angular Material's `MatAutocomplete` dressed in the CoreUI form look (Docs/38 pattern C) —
> Material is already a project dependency and already blended into the same pages. The search
> is **server-side over the existing `GET /api/user/list?search=&page=`** (manager sees
> subordinates, admin everyone — the same access scope the wallet/owner surfaces are gated by),
> first page only: the user list is never loaded client-side. One shared CVA component
> (`@components/user-picker`, D1) serves all three consumers: the wallet target field, the
> create-user owner field and the set-owner modal (D8). The value stays a plain username — free
> text remains valid because the server re-validates access and the `/wallet?target=` deep link
> prefills an unsearched value (D4). Theming goes through `mat.autocomplete-overrides` in
> `scss/_material.scss` (the established Material-integration home), and the record's one real
> integration risk — the CDK overlay rendering *under* a CoreUI modal — is fixed by raising
> `.cdk-overlay-container` to z-index 1060 (D6), which also fixes the latent same bug for the
> history datepicker. No backend or DB change.

منبع: درخواست مالک (جلسه 2026-12-06): «در صفحه کیف پول گزینه حساب … باید انتخابی باشد … این کاربر
باید در یک منوی قابل جستجو باشد» + انتخاب صریح دامنه: هر سه مصرف‌کننده (کیف پول + هر دو فیلد owner
صفحه کاربران) در همان تغییر. سند طرح: `.kilo/plans/1796588859200-user-picker-plan.md`.

## ۱. زمینه

- فیلد «حساب» صفحه کیف پول (`wallet.component.html`) و هر دو فیلد owner صفحه کاربران
  (`create_owner` در فرم ساخت، `new_owner` در مودال set-owner) ورودی متنی آزادِ username بودند —
  ادمین نام را از حفظ تایپ می‌کند و خطای تایپی فقط در سمت سرور (`LoadJobContext` /
  `SetOwner`) کشف می‌شود.
- تعداد کاربرها برای یک `<select>` ساده زیاد است؛ CoreUI (نسخه‌ی `@coreui/angular@~5.4`) هیچ
  کامپوننت typeahead/autocomplete ندارد — `cSelect` فقط select بومی استایل‌شده است.
- پروژه از قبل `@angular/material@^19.2` دارد و آن را در همان صفحات با CoreUI مخلوط می‌کند
  (`mat-table` + `mat-paginator` + `_material.scss`).
- جستجوی access-scoped از قبل روی بک‌اند هست: `GET /api/user/list?search=&page=`
  (UserController، `ManagerPolicy` — ادمین همه، مدیر زیرمجموعه‌ی خود). مسیر `/wallet` با
  `adminGuard` گارد شده و فیلدهای owner ادمینی‌اند؛ پس endpoint برای همه‌ی مصرف‌کنندگان
  مجاز است. **بدون هیچ تغییری در بک‌اند/دیتابیس.**

## ۲. تصمیم‌ها

### D1 — کامپوننت مشترک با قرارداد ControlValueAccessor ✅

`app-user-picker` در `@components/user-picker/` (هم‌خانواده‌ی `axis-buttons`/`choice-cards`/
`captcha-input`). کلاس `ControlValueAccessor` را پیاده می‌کند تا `[(ngModel)]` هر سه مصرف‌کننده
بی‌تغییر بماند؛ `@Input() id` به input داخلی پاس می‌شود (تطابق `label[for="walletTarget"]`
می‌ماند) و `@Input() placeholder` مقدار پیش‌فرض `global.user-picker.placeholder` را می‌پوشاند.
`@Output() selected` وقتی شلیک می‌شود که گزینه‌ای (Enter/ماوس) برداشته شود — بعد از نوشتن مقدار.

**کشف پیاده‌سازی**: `MatAutocompleteTrigger` خودش یک CVA است (`MAT_AUTOCOMPLETE_VALUE_ACCESSOR`
با `useExisting: MatAutocompleteTrigger`)؛ پس `[formControl]` روی input در واقع از طریق
accessor خود تریگر می‌نشیند ( DefaultValueAccessor کنار می‌رود) — writeValue تریگر با
microtask به input می‌نویسد و تایپ/انتخاب از همان مسیر به کنترل برمی‌گردد. حدس type-level
دومی هم اصلاح شد: خروجی `optionSelected` (و `opened`/`closed`) روی **کامپوننت پنل**
(`mat-autocomplete`) تعریف شده، نه روی تریگر — بایندن روی input در build با NG5 خطا می‌دهد و
در runtime هرگز fire نمی‌شود.

### D2 — جستجوی سمت سرور، هرگز لیست کامل سمت کلاینت ✅

یک Subject: تایپ هر term (بدون حداقل طول) و فوکوس، پس از `debounceTime(300)` از طریق
`switchMap` به `UsersService.list(term.trim() || undefined, 1)` می‌رود — فقط صفحه‌ی اول (۲۰
سطر) به گزینه‌ها می‌رسد. term خالی = مرور صفحه‌ی اول (بدون پارامتر `search`). `loading` در
`beginSearch` **همگام** true می‌شود (نه بعد از debounce) تا پنلِ باز از پنجره‌ی debounce هم ردیف
«در حال جستجو…» نشان دهد، نه flash «کاربری یافت نشد»؛ `lastSearched` تکرارِ فوکوس با همان
term را dedupe می‌کند؛ خطای درخواست گزینه‌های قبلی را نگه می‌دارد (بی‌صدا). superseded شدن
آخرین جستجو به‌واسطه‌ی unsubscribe واقعی است — در HttpTestingController به‌صورت
`TestRequest.cancelled` دیده می‌شود (پین تست).

### D3 — سطر گزینه ✅

`[value]="row.username"` — مقدارِ برداشته‌شده رشته‌ی username خالص است. سطر: username
(`.ltr`، بولد) + «نام نام‌خانوادگی» به‌عنوان `text-body-secondary`. سالد/نقش در گزینه نمی‌آید
(قواعد نمایش Docs/35 دست نمی‌خورند).

### D4 — متن آزاد معتبر می‌ماند؛ picker کمکی است، اعتبارسنج نیست ✅

سرور در `LoadJobContext(target)` دسترسی را دوباره چک می‌کند؛ دیپ‌لینک `/wallet?target=`
(کارت کاربر، IDEAS 5 D7) مقداری را پیش‌پر می‌کند که هرگز جستجو نشده؛ مقدار خالی = جدا کردن
owner (`submitOwner` → `|| null`) باید کار کند. پس ورودی non-option هم پذیرفته می‌شود و
`requireSelection` (ورودیِ موجود روی پنل در Material 19.2) باید **خاموش** بماند — روشن‌کردنش
دیپ‌لینک و detach را می‌شکند. `writeValue` با `emitEvent: false` می‌نویسد (نوشتنِ هاست جستجو
راه نمی‌اندازد و echo نمی‌کند).

### D5 — تم از مسیر رسمی متریال، نه selector سراسری ✅

پنل autocomplete در CDK overlay در ریشه‌ی document رندر می‌شود؛ CSS با encapsulation عادی
به chrome پنل نمی‌رسد. تم‌کردن از طریق `@include mat.autocomplete-overrides((background-color:
var(--cui-body-bg)))` در `scss/_material.scss` — همان الگوی `mat.select-overrides` فایل؛
override فونت `.mat-mdc-option` هم از قبل سراسری است و گزینه‌ها را پوشش می‌دهد. (توکن نام
autocomplete در Material 19.2 `background-color` است — **نه** `panel-background-color` که
نامِ select است.) محتوای گزینه‌ها (spans داخل `mat-option`) projected هستند و scope استایل
کامپوننت را نگه می‌دارند — پس scss خود کامپوننت کافی است و `ViewEncapsulation.None` لازم
نشد. `yarn check-theme` پاک.

### D6 — ترمیم پشته‌سازی overlay (ریسک واقعی یکپارچه‌سازی) ✅

CDK overlay container به‌صورت پیش‌فرض z-index 1000 دارد؛ CoreUI/Bootstrap modal روی
1050/1055 می‌نشیند — پنل داخل مودال‌های ساخت کاربر و set-owner زیر مودال می‌ماند.
`.cdk-overlay-container { z-index: 1060; }` در `_material.scss` (خانه‌ی یکپارچه‌سازی
متریال): بالای modal، زیر popover (1070) و toast (1090) — پیام‌های ToasterComponent بالای
پنل می‌مانند. همین قانون، باگِ نهفته‌ی همان خانواده را برای datepicker تاریخچه (تنها overlay
دیگرِ موجود) هم می‌بندد. **بازبینی بصری در dev-run الزامی است** (Karma پشته‌سازی را نمی‌بیند).

### D7 — i18n در بسته‌ی global ✅

کلیدهای کامپوننت مشترک در `public/texts/global.json` زیر namespace تازه‌ی `user-picker`:
`placeholder` / `no-match` / `loading`. مسیر ترجمه با **نام فایل** resolve می‌شود، پس
کلیدها `global.user-picker.*` خوانده می‌شوند (نه `user-picker.*` — همین اشتباه در اجرا رخ
داد و تست گرفتش). کلیدهای مرده‌ی جایگزین‌شده حذف شدند: `management.wallet.target-holder` و
`management.users.fields.owner-holder` (جستجو شد؛ مصرف‌کننده‌ای نمانده).

### D8 — سه مصرف‌کننده ✅

1. **کیف پول** — input متنی target شد `<app-user-picker id="walletTarget" [(ngModel)]="target"
   (keyup.enter)="applyTarget()" (selected)="applyTarget()" />`. Enter با پنلِ باز اول گزینه را
   برمی‌دارد بعد keyup می‌رسد؛ Enter متنیِ آزاد مستقیم اعمال می‌شود. دوبار اعمال با dedupe
   بسته می‌شود: `applyTarget` وقتی `target.trim() === loaded_target` (آخرین term لودشده) no-op
   است.
2. **فرم ساخت** — `create_owner` شد picker با همان `[ngModelOptions]="{ standalone: true }"`;
   بازیِ `@if (!create_owner.trim())` برای نمایش گروه دست‌نخورده ماند (CVA همان property رشته‌ای
   را می‌نویسد).
3. **مودال set-owner** — `new_owner` شد picker؛ `(keyup.enter)="submitOwner()"` حذف شد
   (Enter حالا انتخاب گزینه است و POST آن‌یادُوت نیست — ثبت فقط با دکمه)؛ فیلد `cLabel` گرفت
   که نداشت (الگوی C فاز ۳ Docs/38 — فرم create از قبل داشت).

### D9 — تست‌ها ✅

`user-picker.component.spec.ts` (۶ spec، الگوی captcha-input: provideHttpClient +
HttpTestingController + `API_BASE_URL '/api'` + provideNoopAnimations):

- مرور با فوکوس (`GET /api/user/list?page=1`) و رندر گزینه‌ها (پنل با `MatAutocompleteTrigger
  .openPanel()` باز می‌شود — گزینه‌ها در overlay در سطح document رندر می‌شوند، نه داخل المنت
  کامپوننت؛ پاک‌سازی با `OverlayContainer.ngOnDestroy()`);
- ردیف «در حال جستجو…» در پنجره‌ی debounce (loading همگام true می‌شود) و بعد جستجوی term;
- supersession: درخواست کهنه در mock backend `cancelled` می‌شود (flush روی cancelled خطا دارد —
  به‌جای شبیه‌سازی پاسخ دیرهنگام، خودِ cancellation پین شد) و گزینه‌های تازه را نمی‌شکند;
- «کاربری یافت نشد.» فقط روی نتیجه‌ی settle شده;
- ngModel دوطرفه — مقدار اولیه‌ی هاست با `flushMicrotasks()` (کشف: `NgModel._updateValue`
  مقدار اولیه را با **microtask** می‌نویسد؛ assert همگام رشته‌ی خالی می‌بیند)، تایپ زنده
  propagate می‌شود و نوشتن هاست جستجو نمی‌اندازد (`expectNone`);
- انتخاب گزینه: مقدار از مسیر واقعی — emit روی خروجی `optionSelected`ِ **پنل** (اثبات wiring
  قالب؛ همان که build گرفت) + شبیه‌سازی نوشتن Material در input.

هر دو spec مصرف‌کننده سبز ماندند (wallet ۶/۶ — picker فقط روی فوکوس درخواست می‌زند و fixture
فوکوس نمی‌کند؛ users ۴۷/۴۷ — مودال‌ها بسته‌اند و تست‌ها فیلدها را مستقیم ست می‌کنند).

### D10 — کامیت‌ها ✅

سه کامیت موضوعی: ① کامپوننت مشترک + spec + کلیدها + `_material.scss` + مستندات
(Docs/40/38§5/18§4/AGENTS.md)؛ ② مصرف‌کننده‌ی کیف پول؛ ③ فیلدهای owner صفحه کاربران.

## ۳. اجرا

اجرای کامل مطابق طرح؛ سه انحراف/کشفِ ثبت‌شده در D1 (خروجی روی پنل نه تریگر — build گرفت)،
D2 (loading همگام، نه بعد از debounce) و D7 (پیشوند نام فایل در مسیر ترجمه). `ViewEncapsulation.None`
از طرح لازم نشد (D5). اعتبارسنجی: فرانتند **۳۶۴/۳۶۴ سبز** (۳۵۸ قبلی + ۶ spec جدید،
FirefoxHeadless)، `yarn build` موفق، `yarn check-theme` پاک. بک‌اند دست نخورده.

## ۴. باز

- **بازبینی بصری در dev-run** (مرحله‌ی ۶ طرح): تایپ فیلتر سمت سرور، انتخاب → reload تاریخچه،
  دیپ‌لینک `?target=`، پنل بالای مودال‌های ساخت/set-owner و زیر toast، چیدمان RTL، تم روشن/تیره
  — Karma پشته‌سازی و رنگ را نمی‌بیند.
- **دنباله‌دارها**: فیلتر renewals و جستجوی جدول کاربران — UX فیلتر جدول می‌مانند (picker
  نیستند). ورودی username دیگری که امروز جستجو بخواهد وجود ندارد.
- Enter روی فیلد owner مودال دیگر فرم را ثبت نمی‌کند (انتخاب گزینه است) — ثبت با دکمه؛
  تصمیم آگاهانه برای POST غیر idempotent.
