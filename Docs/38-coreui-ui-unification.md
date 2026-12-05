# ۳۸ — یکپارچه‌سازی تم CoreUI در کل رابط کاربری

> **English summary**: Decision record for the last open TODO.md item (line 16: «use the CoreUI theme more across the whole UI — both colors and components»). An audit of all 28 templates found the CoreUI core already in use (cards, modals, header/sidebar/footer, toasts, badges, alerts, spinners, placeholders, widgets) and four concrete inconsistencies: **(1)** four different text-field patterns coexist — input-group with a Persian label as prepend (server form, wallet, receipts/users/renewals filters), input-group with icon + placeholder (auth pages), the canonical `cLabel` + `cFormControl` grid (user-detail, plans, groups), and one completely unstyled input (`renewal.component.html:47` — its `cText` attribute is **not a CoreUI directive**; it is a no-op, which is why the VPN-username field renders frameless); **(2)** dead theme classes (`bg-light-*` in `history.component.html:64` does not exist in CoreUI v5) and hard-coded hex colors outside the theme (`choice-cards`, `home`, `dashboard`, `_scrollbar`); **(3)** `getColor(ResultStatus)` copy-pasted in 7 components; **(4)** the admin tables' chrome (toolbar, loading state, empty row, wrapper shadow) differs page by page. The record fixes the canonical patterns (D1–D9) and cuts the work into **11 executable phases** — each an independently mergeable session that runs its phase, updates the specs, and records its result in §5 of this document. Total: ~30 template/style/ts files + ~25 spec files, ~15–20 themed commits, core phases ≈ 10–13 focused hours.

تاریخ: ۲۰۲۶-۱۲-۰۵. تصمیم و فازبندی ثبت‌شده؛ اجرا فاز به فاز (هر جلسه یک فاز، نتیجه در §۵).

---

## ۱. مسئله

`TODO.md:16` — «استفاده بیشتر از تم coreui در کل رابط کاربری: هم رنگ‌بندی و هم استفاده از componentها». نمونهٔ صریح مالک: فیلد نام کاربری صفحهٔ تمدید باید از الگوی Form Control مستندات CoreUI (`cLabel` + `cFormControl`) پیروی کند و چون بعداً قرار است نام کاربر VPN **پیشوند** بگیرد، ساختار باید input-group با prepend باشد (قرینهٔ الگوی موجود `@suffix` در `register.component.html:38`). به‌علاوه خواستهٔ یکپارچه‌سازی: مثلاً input متنیِ فرم ویرایش کاربر با فرم ویرایش سرور یکی نیست.

## ۲. ممیزی وضعیت فعلی (۲۰۲۶-۱۲-۰۵)

### ۲.۱ چهار الگوی «یک فیلد متنی»

| الگو | کجا | شکل |
|---|---|---|
| A. `c-input-group` + برچسب فارسی داخل گروه | `servers.component.html:208` (فرم سرور)، سطر adjust کیف پول `wallet.component.html:8`، فیلتر `receipts.component.html:6`، مودال ساخت کاربر `users.component.html:227-258` (role/owner/group)، فیلتر `renewals.component.html:5` | برچسب داخل کادر |
| B. `c-input-group` + آیکون + placeholder | `login`، `register`، `change-password`، `captcha-input`، مودال ساخت کاربر (username/password/email/mobile)، فیلتر تاریخ `history:6` | آیکون داخل کادر |
| C. `label.form-label` بالای فیلد + `cFormControl` در گرید `row g-3` | `user-detail-modal.component.html:24-79` (فرم ویرایش کاربر)، مودال `plans:76`، مودال `groups:52` | الگوی کانونی مستندات CoreUI |
| D. input بدون استایل | `renewal.component.html:47` (`cText` بی‌اثر) | بدون قاب |

### ۲.۲ یافته‌های ریز

- **`cText` دایرکتیو نیست**: در `@coreui/angular` چنین selector‌ای وجود ندارد (متن‌مرتبط‌ها: `cFormControl`، `cFormText`، `cTextColor`، `cTextBgColor`)؛ importهای `renewal.component.ts` هم ندارندش. فیلد نام کاربری تمدید عملاً بدون `.form-control` رندر می‌شود.
- **`bg-light-*` مرده**: `history.component.html:64` کلاس داینامیک `bg-light-{{color}}` می‌سازد؛ این کلاس‌ها در CoreUI v5 تعریف نشده‌اند (میراث v4/BS4) — رنگ‌بندی ستون مقدار تاریخچه فعلاً بی‌اثر است.
- **hex خام بیرون تم**: `choice-cards.component.scss:2` (`#3c4b64` — در دارک‌مود tint روشن می‌ماند)، `home.component.scss` (`#478ac9`، `#db545a`، `#444`، `#666`، `#0003`)، `dashboard.component.scss:13` (`#26a5e4` تلگرام)، `_scrollbar.scss:22,28` (`#999`، `#444`).
- **`getColor` هفت‌بار کپی**: `login`، `register`، `forgot-password`، `change-password`، `home`، `captcha-input`، `history` — نگاشت `ResultStatus`→رنگ، عیناً تکرارشده.
- **textarea خام**: `servers.component.html:336` با `class="form-control"` به‌جای دایرکتیو `cFormControl`.
- **chrome جدول‌ها**: هر کامپوننت spec دارد (بزرگ‌ترین‌ها: `servers` ۱۱۰۷ خط، `renewal` ۸۱۹ خط، `users` ۶۶۸ خط) — پس هر تغییر قالب، spec همان کامپوننت را هم لمس می‌کند. سه جدول بدون wrapper (`plans:10`، `groups:10`، `renewals:12`) و شش جدول با `mat-elevation-z8` (سایهٔ Material روی کارت CoreUI). نوار ابزار (عنوان + دکمهٔ ساخت + spinner لود) و ردیف no-rows بین صفحات یکسان نیست.
- **سوییچ حالت دستی**: حالت تمدید/اکانت‌جدید (`renewal:7-16`) و فایل/متن رسید (`payment:93-102`) با `btn-group` + toggle رنگی primary/secondary ساخته شده‌اند.
- **بولی‌ها checkbox خام**: فیچرهای سرور (`servers:260`)، active قلمرو/پلن، self-service کاربر — همه مفهوم on/off.
- **hintها**: ~۲۰ hint بلوکی به‌صورت `small.text-body-secondary` پراکنده (servers ۱۰، plans ۷، receipts ۶، groups ۲، user-detail) + گام‌های تست اتصال سرور.

## ۳. تصمیم‌ها

| # | تصمیم |
|---|---|
| D1 | **الگوی کانونی فیلد به تفکیک زمینه**: صفحات ورود/ثبت‌نام/بازیابی = الگوی B (input-group + آیکون + placeholder — از قبل یکدست). **مودال‌های ادمین (فیلد زیاد) = الگوی C** (`cLabel` بالای فیلد + `cFormControl` + گرید `row g-3`) — الگوی رسمی مستندات CoreUI، بدون شکستن برچسب در موبایل، با جای `c-form-feedback`. input-group فقط برای کاربرد واقعی‌اش: آیکون، **واحد** (GB/تومان/Mbps)، **پیشوند/پسوند** (پیشوند آیندهٔ نام کاربری VPN مثل `@suffix` رجیستر) و اکشن (دکمهٔ جستجو). |
| D2 | **قانون رنگ**: hex خام فقط در `_theme.scss` و رنگ برند (`--brand-telegram`)؛ هر جای دیگر متغیر `--cui-*` (یا `color-mix` روی آن). جایگزینی‌های مشخص (بعد از اجرای فاز ۶): tint کارت‌ها `var(--cui-dark, #212631)` — مقدار واقعی `--cui-dark` در v5.3.1 همان gray-900 است، navy قدیمی `#3c4b64` در تم پیش‌فرض v5 وجود ندارد؛ `bg-light-*` مرده → `text-bg-*` (هم‌خانوادهٔ `account-status`/`axis-buttons`)؛ home → `--cui-primary/danger/secondary-color/body-color/dark/light` — CTA با primary (info واقعی `#39f` کنتراست متن سفید ندارد) و اسکریم hero مشکیِ ثابت `rgba(0,0,0,.2)` می‌ماند چون متن hero در هر دو مود سفید-روی-عکس است؛ scrollbar → `--cui-gray-600/800` (فاز ۶ تأیید کرد که `--cui-gray-*` در `_root.scss` منتشر می‌شود). |
| D3 | **chrome جدول‌ها**: `mat-table` + `mat-paginator` + `matSort` می‌ماند (انتخاب عمدی؛ پل `_material.scss` به `--cui-*`؛ Smart Table نسخهٔ PRO است). یکسان‌سازیِ پوسته: نوار ابزار یکسان (عنوان + ساخت + spinner لود)، wrapper یکسان، ردیف no-rows یکسان، paginator همیشه داخل wrapper؛ `mat-elevation-z8` → سایه/بوردر خود کارت CoreUI. |
| D4 | **کامپوننت‌های بیشتر (همهٔ free)**: hint بلوکی → `c-callout` (قاعده: فقط hint توضیحیِ بلوکی؛ `small` کنارِ فیلدِ واحد می‌ماند)؛ سوییچ حالت → الگوی رسمی `btn-check` + label `cButton` (Checks→Buttons)؛ بولی‌ها → `form-switch`؛ breadcrumb مسیر ادمین → `c-breadcrumb`؛ نسبت مصرف → `c-progress`؛ حالت لود جدول‌های لخت → `c-spinner`/`c-placeholder` مطابق الگوی dashboard. |
| D5 | **حذف کدهای مرده/بی‌اثر**: `cText` (فاز ۱) و کلاس `bg-light-*` (فاز ۶) و textarea خام سرور (فاز ۲). |
| D6 | **تولبار در برابر مودال**: نوار فیلتر بالای جدول = الگوی فشردهٔ input-group آیکونی/برچسبی یکسان در همهٔ صفحات (فاز ۳ تعیین و اعمال می‌کند)؛ داخل مودال همیشه D1-C. |
| D7 | **`getColor` مشترک**: یک تابع در `message-handler` (نگاشت `ResultStatus`→رنگ)؛ نگاشت `EventType`→رنگِ تاریخچه جدا می‌ماند (دامنهٔ متفاوت). |
| D8 | **گارد نگهدارنده**: اسکریپت چک (grep ساده در CI) که hex خام در scss کامپوننت‌ها (به‌جز `@icons`، رنگ برند و fallback داخل `var()`ها) و کلاس `bg-light-*` را رد کند — پروژه stylelint/eslint ندارد؛ اسکریپت + بند Docs/38 جایگزین. |
| D9 | **فرایند**: هر فاز یک جلسه = PR کامل مستقل (کد + spec + به‌روزرسانی همین سند)؛ DoD هر جلسه: `yarn test --watch=false --browsers=FirefoxHeadless` سبز (Firefox طبق Docs/18) + بازبینی بصری. کامیت‌های خرد موضوعی طبق AGENTS.md. ردیف `TODO.md:16` با پایان فاز ۱۰ بسته می‌شود. |

## ۴. فازهای اجرایی (۱۱ فاز — هر جلسه یک فاز)

> **قاعدهٔ ثبت**: جلسهٔ اجراکننده، فاز را کامل می‌کند و نتیجه را در جدول §۵ (تاریخ، کامیت‌ها، انحراف از طرح، تست‌ها) می‌نویسد. اگر فازی از برآورد فراتر رفت، همان‌جا به دو نیم تقسیم می‌شود (مرز شکست طبیعی: «مودال/صفحه per کامیت»). فازهای ۱–۹ به‌ترتیب؛ فاز ۱۱ اختیاری است و اگر اجرا شد **قبل از** فاز ۱۰؛ فاز ۱۰ همیشه آخرین جلسهٔ زنجیره است.

| فاز | دامنه | فایل‌های اصلی | خروجی (کامیت) | برآورد |
|---|---|---|---|---|
| **۱** | **نمونهٔ TODO**: فیلد نام کاربری تمدید → `c-input-group` با slot پیشوند (`@if (usernamePrefix)`) + `cFormControl` + `ltr`؛ حذف `cText` بی‌اثر. ساختار قرینهٔ `@suffix` رجیستر — وقتی پیشوند اضافه شد فقط `cInputGroupText` پر می‌شود. | `renewal.component.html:47`، `renewal.component.ts` (importها)، `renewal.component.spec.ts` (۸۱۹ خط — import + assertion رندر فیلد) | 1 code | ~۱ ساعت |
| **۲** | **فرم سرور → الگوی C**: مودال اصلی سرور — ۸ input-group برچسب‌دار → `cLabel` + `cFormControl` در گرید؛ textarea خط ۳۳۶ → دایرکتیو `cFormControl` (نه کلاس خام)؛ مودال قلمرو و select نحوهٔ اتصال مودال کانفیگ هم الگوی A دارند و در همین فاز می‌روند. | `servers.component.html` (هر سه مودال)، `servers.component.ts`، `servers.component.spec.ts` (۱۱۰۷ خط) | 1–2 کامیت | ~۲–۳ ساعت (سنگین‌ترین spec) |
| **۳** | **بقیهٔ الگوی A→C + تولبارها**: مودال ساخت کاربر (role/owner/group → C)؛ فیلتر `renewals:5` (input لخت + select → input-group آیکونی مطابق جستجوی کاربران)؛ تعیین الگوی تولبار (D6) و اعمال روی فیلتر receipts و سطر adjust کیف پول. | `users.component.html` (+spec ۶۶۸)، `renewals.component.html` (+spec ۹۶)، `receipts.component.html` (+spec ۱۶۷)، `wallet.component.html` (+spec ۱۶۰) | 1–2 کامیت | ~۱–۲ ساعت |
| **۴** | **hintهای بلوکی → `c-callout`**: capacity-hint، key-hint، key-status، transport-stored، config-after-create در servers؛ calculator-hint و base/ceiling و tester-hint در plans؛ hintهای groups و receipts؛ verify-note کاربر؛ گام‌های تست اتصال (servers test-modal) به callout با رنگ نتیجه. | `servers`، `plans`، `groups`، `receipts`، `user-detail-modal` (+specها — تغییر import-level) | 1 کامیت | ~۱–۱.۵ ساعت |
| **۵** | **سوییچ حالت + بولی‌ها**: حالت تمدید/اکانت‌جدید (`renewal:7-16`) و فایل/متن (`payment:93-102`) → `btn-check` + label `cButton` (حالت active از رنگ); checkboxهای بولی (فیچرهای سرور، active قلمرو/پلن، self-service) → `form-switch`. | `renewal` (+spec ۸۱۹ — assertion حالت‌ها)، `payment` (+spec ۱۹۹)، `servers`، `plans`، `users` (+specها) | 2 کامیت (یکی renewal، یکی بقیه) | ~۱–۱.۵ ساعت |
| **۶** | **رنگ‌ها → متغیرهای تم** (D2): `choice-cards.scss` → `var(--cui-dark, #3c4b64)`؛ `history.component.html:64` `bg-light-*` → `text-bg-*`؛ شش hex خانهٔ `home`؛ `#26a5e4` → `--brand-telegram` تعریف‌شده در `_theme.scss`؛ `_scrollbar.scss` → `--cui-gray-*`. | `choice-cards.scss`، `history.component.html/ts` (+spec ۱۲۵ — اگر کلاس را assert می‌کند)، `home.component.scss` (+spec ۷۰)، `dashboard.component.scss`، `_theme.scss`، `_scrollbar.scss` | 1–2 کامیت | ~۱–۱.۵ ساعت (ایزوله — جلسهٔ «کم‌انرژی») |
| **۷** | **جدول‌های لخت** (plans/groups/renewals): wrapper مطابق بقیه + حالت لود (`c-spinner` در نوار عنوان یا `c-placeholder` ردیف‌ها) + ردیف no-rows یکسان. | `plans.component.html` (+spec ۳۹۸)، `groups.component.html` (+spec ۱۰۶)، `renewals.component.html` (+spec ۹۶) | 1 کامیت | ~۱.۵ ساعت |
| **۸** | **تولبار و سایهٔ جدول‌های wrapper-دار** (users/servers+realms/wallet/receipts/history): نوار ابزار یکسان (عنوان + ساخت + spinner + جستجو)، `mat-elevation-z8` → سایه/بوردر CoreUI، paginator داخل wrapper. | همان پنج قالب (+specها — import-level) | 1 کامیت | ~۱.۵ ساعت |
| **۹** | **ددآپ `getColor` + گارد** (D7/D8): تابع مشترک در `message-handler` + حذف ۷ کپی؛ اسکریپت چک hex/`bg-light-*` (مثلاً `Frontend/scripts/check-theme.mjs` + قلع به CI اگر رانر موجود است). | `message-handler` + ۷ کامپوننت (+specها)، اسکریپت چک | 2 کامیت | ~۱ ساعت |
| **۱۰** | **بستن کارها** (همیشه آخرین جلسه): tick `TODO.md:16` با خلاصه؛ نهایی‌سازی §۵ و بندهای «باز» این سند؛ به‌روزرسانی `Docs/10-frontend.md`؛ ردیف Docs/18 §4 برای تست‌های اضافه‌شدهٔ فازها. | `TODO.md`، `Docs/38`، `Docs/10`، `Docs/18` | 1 docs | ~۰.۵–۱ ساعت |
| **۱۱** | **(اختیاری — قبل از فاز ۱۰ اگر اجرا شد)**: 11a) `c-breadcrumb` مسیر بخش‌های ادمین در default-layout؛ 11b) `c-progress` نسبت مصرف ظرفیت سرور/قلمرو + لودینگ تصویر رسید — **پیش‌نیاز 11b: بررسی API** (مقدار consumed در سطر سرور/قلمرو در دسترس است؟). | `default-layout`، `servers`، `receipts` | 1 کامیت به‌ازای هر زیربخش | ~۱–۲ ساعت هرکدام |

## ۵. گزارش اجرا (هر جلسه اینجا پر می‌کند)

| فاز | تاریخ | کامیت‌ها | انحراف/یادداشت | تست |
|---|---|---|---|---|
| ۱ | ۲۰۲۶-۱۲-۰۵ | `feat(renewal): coreui input-group for the vpn-username field (Docs/38 phase 1)` | slot پیشوند **ساختاری** است — `@if (usernamePrefix)` با property بی‌منبع ساخته نشد (کد مرده؛ هیچ منبع داده‌ای برای پیشوند وجود ندارد: `usernameSuffic` رجیستر ساختِ client-sideِ خودِ کاربر پنل است و `suggest-username` نام کامل را می‌دهد). پیشوند آینده = یک سطر `cInputGroupText` prepend داخل همین گروه، قرینهٔ append `@suffix` رجیستر. نکتهٔ فرایندی: `InputGroupComponent` باید علاوه بر import ماژول در آرایهٔ `@Component.imports` هم می‌نشست (خطای اول NG0304 همین بود). | `renewal.component.spec.ts` assertion جدید در تست خرید اول (`.input-group input.form-control` + مقدار پیشنهادی)؛ سوئیت کامل: ۳۴۷/۳۴۸ سبز — تنها شکست از-قبل-موجودِ بی‌ربط: `UsersComponent` «each row has exactly one ⋮ toggle…» که کامیت خارجی `a1ba58c` (پیچیدن دکمه‌های اکشن در `div.d-inline-flex`) selector مستقیم `td.actions-cell > button` را شکسته و spec خودش به‌روز نشده — بازتولیدشده در اجرای تنها و بی‌ربط به این فاز؛ تکلیفش در فاز ۱۰/Docs/18 ثبت می‌شود |
| ۲ | ۲۰۲۶-۱۲-۰۵ | `feat(servers): modal forms to the canonical field pattern (Docs/38 phase 2)` | هر سه مودال (فرم سرور، قلمرو، کانفیگ) در یک کامیتِ واحد (نه ۱–۲) — تغییرها همه در یک قالب/یک spec بودند و پاره‌کردن فایل بین دو کامیت هزینهٔ بیشتری از ارزشش داشت. layout دو-ستونه `col-md-6` با جفت‌های (نام|IP) و (دامنه|قلمرو) و (ظرفیت|سقف کاربران)، OS و فیچرها تمام-عرض؛ hintها سرِ جای خودشان `small.text-body-secondary` ماندند (callout = فاز ۴) و checkboxها ماندند (switch = فاز ۵)؛ رفتار بایت‌به‌بایت یکسان (همان ngModelها/کلیدهای i18n/فیلدهای شرطی)؛ `cLabel` (دایرکتیو رسمی CoreUI — همان `form-label`) + حذف `InputGroup*` از imports؛ textarea کانفیگ با دایرکتیو `cFormControl` (فقط file-input خام `key-upload` بی‌لمس). خطای فرایندی: سه ویرایش اول به‌اشتباه روی checkout مخزن اصلی (absolute path) نشست — با reverse-edit بازگردانده شد (`diff` = IDENTICAL) و همان تغییرها روی فایل‌های worktree اعمال شد. | spec: assertion الگوی C به تست فرم ساخت اضافه شد (۰ input-group، ۷ `label.form-label`، `for="serverName"` و لیبل بالای فیلد)؛ تست اسکرولِ پنجرهٔ کوتاه بدون تغییر سبز ماند (چیدمان بلوکی + `[scrollable]`). سوئیت کامل ۳۴۷/۳۴۸ — تنها شکست همان UsersComponent از-قبل-موجود (تأیید مستقل با اجرای سوئیت روی HEAD تمیزِ مخزن اصلی: همان ۱ شکست، بدون هیچ تغییر فاز ۱/۲؛ تحلیل ریشه در ردیف فاز ۱). |
| ۳ | — | — | — | — |
| ۴ | — | — | — | — |
| ۵ | ۲۰۲۶-۱۲-۰۵ | `feat(renewal): radio toggle buttons for the renewal mode (Docs/38 phase 5)` + `feat(frontend): form-switch booleans and the payment receipt mode toggle (Docs/38 phase 5)` (شامل همین ردیف و سند طرح جلسه) | اجرا کامل مطابق طرحِ شش‌سایته، بدون انحراف: هر دو سوییچ حالت رادیو `btn-check` شدند (تمدید یک‌طرفه `[ngModel]`+`switchMode($event)` تا گارد ردِ new-account برقرار بماند؛ پرداخت دوطرفه `[(ngModel)]`)، چهار بولی (فیچرهای سرور، active قلمرو، active پلن، self-service) `c-form-check [switch]` شدند و چک‌باکس‌های چندانتخابی پلن ماندند؛ لیبل‌ها همان color-binding داینامیک را نگه داشتند و سایهٔ active رسمی `.btn-check:checked + .btn` روی آن می‌نشیند؛ کلاس‌های اضافی قدیمی (`form-check-input` تکراری پلن، `mt-0` ترازبندی سرورها) حذف شدند؛ assertion اختیاری طرح اجرا شد (جفت رادیوی `renewalMode` + checked=mod در تست Docs/36 spec تمدید). این بار دام absolute-path رخ نداد — همهٔ ویرایش‌ها با مسیر نسبیِ worktree. | سوئیت کامل ۳۴۷/۳۴۸ — تنها شکست همان قرمز از-قبل-موجودِ `UsersComponent` (تحلیل ریشه در ردیف فاز ۱؛ عین baseline)؛ spec تمدید شامل assertion جدید سبز. بازبینی بصری (روشن/تیره: سوییچ حالت تمدید، حالت فایل/متن رسید، سوییچ‌های فیچر/قلمرو/پلن/self-service — جای سوییچ در RTL) نزد مالک باز (§۶). |
| ۶ | ۲۰۲۶-۱۲-۰۵ | `5d976d9` — `feat(frontend): replace hard-coded colors with CoreUI theme variables (Docs/38 phase 6)` + همین کامیت docs | اجرا کامل مطابق طرح با پنج انحراف ثبت‌شده در D2: (۱) `--cui-gray-*` منتشر می‌شود، نگاشت gray-600/800 درست بود و fallbackها با مقادیر واقعی (#6d7d9c/#323a49) هم‌راستا شدند؛ (۲) CTA خانه به `--cui-primary` رفت؛ (۳) اسکریم hero مشکی ثابت ماند؛ (۴) tint کارت‌ها/فوتر خانه حالا `--cui-dark`=#212631 را دنبال می‌کنند؛ (۵) کلاس‌های مردهٔ `w-=100`/`bg-sucess` از `home.component.html` حذف شدند. `#26a5e4` تلگرام → `--brand-telegram` در `_theme.scss`؛ `bg-light-*` تاریخچه → `text-bg-*`؛ گارد hex دستی: فقط برند و fallbackهای داخل `var()` باقی‌اند. نکتهٔ فرایندی: ویرایش‌ها ابتدا به‌اشتباه روی checkout مخزن اصلی نشستند (absolute path — همان دام فاز ۲)؛ با `git restore` بازگردانده شدند و روی فایل‌های worktree اعمال شدند. | سوئیت کامل ۳۴۷/۳۴۸ سبز — تنها شکست همان قرمز از-قبل-موجودِ `UsersComponent` (تحلیل ریشه در ردیف فاز ۱؛ بازتولید مستقل با اجرای ایزولهٔ spec)؛ specهای فاز ۶ (history/home/dashboard) همه سبز؛ هیچ class-assertion در specها نبود پس Docs/18 §4 دست‌نخورده ماند. بازبینی بصری (روشن/تیره: کارت تلگرام، کارت‌های choice، ستون مقدار تاریخچه، فرود، اسکرولبار) نزد مالک باز است (§۶). |
| ۷ | — | — | — | — |
| ۸ | — | — | — | — |
| ۹ | — | — | — | — |
| ۱۰ | — | — | — | — |
| ۱۱ | — | — | — | — |

## ۶. باز (عمداً)

- **مهاجرت جدول‌ها به Smart Table** — کامپوننت PRO است؛ `mat-table` می‌ماند (D3).
- **`FormFieldComponent` مشترک** (wrapper label+control+feedback+hint) — ارزیابی بعد از فازهای ۱–۳: اگر تکرار قالب الگوی C آزاردهنده شد ساخته می‌شود، نه از حالا (بدون over-engineering).
- **accordion بخش‌های مودال جزئیات کاربر / ویجت‌های KPI ادمین** — پیشنهادهای اختیاری ممیزی؛ خارج از فازهای ۱–۱۱ مگر اینکه مالک بخواهد.
- **fallbackهای hex داخل `traffic-chart.component.ts`** — فقط برای محیط بدون DOM (تست) به‌کار می‌روند؛ دست‌نخورده.
- فاز 11b تا روشن‌شدن دسترسی API مصرف ظرفیت، «تحت بررسی» است.
- بازبینی بصری فاز ۶ (روشن/تیره): کارت تلگرام داشبورد، کارت‌های choice (tint اندکی تیره‌تر از قبل)، ستون مقدار تاریخچه (اولین بار رنگ می‌گیرد)، دکمه/آیکون/زیرخط/فوتر صفحهٔ فرود، اسکرولبار لیست بلند — به مالک.
- بازبینی بصری فاز ۵ (روشن/تیره): سوییچ حالت تمدید/اکانت‌جدید در هدر کارت تمدید (سایهٔ active جدید + ناوبری کلید جهت‌دار بین دو رادیو)، حالت فایل/متن رسید در صفحهٔ پرداخت، سوییچ‌های فیچر سرور و active قلمرو/پلن و self-service کاربر (جای سوییچ در RTL) — به مالک.
