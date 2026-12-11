# 42 — پیشوند اکانت + کلید سراسری ساخت اکانت: تصمیمات

> **English summary**: Decision record for the account-prefix namespace (idea 4's prefix
> half): the base of a new VPN username moves from the owner's panel username to
> `PanelUser.AccountPrefix` (D1) — same D3 rule of Docs/22, new base. Register, Create and
> the DeployCli seeder default the prefix to the panel username (D3). The guarded block
> adds the column and does **not** backfill existing rows — those stay NULL until an admin
> sets a prefix, which is the same per-user freeze as a deliberate clear, on
> new-account creation, orthogonal to the Docs/40 ladder (D2). Only the admin sets, changes
> or clears it (`set-prefix`, D4): 3..18 chars, letter-start, username charset, a friendly
> 409 through `IsPrefixTaken` and the filtered unique index `UK_PanelUser_AccountPrefix`
> closing the TOCTOU window (D5). The settlement of an issued invoice re-checks only the
> username's shape and uniqueness, never its base — a prefix changed or cleared mid-flight
> never breaks a paid delivery (D6); a user may carry a mixed namespace (old accounts keep
> their names, immutable on the Radius/x-ui side — D7). The wire contract stays full
> usernames; the renewal form renders the prefix as the input-group prepend (the Docs/38
> phase-1 slot finally has a source) and edits the suffix only (D9). The global
> `ManagementOptions:AllowNewAccount` key (D10, **off by default**, changed via config +
> restart, mirrored to the public app-config) freezes new-account *issuance* for every
> non-admin actor — the admin on behalf (and for itself, like the server exemption) keeps
> the tool; renewals, top-ups and settlements are never gated. `canCreateAccount` now needs
> the ladder level **and** a set prefix (D8). Ladder context: Docs/40.

منبع: `IDEAS.md` ایده ۴ (بخش پیشوند) + خواسته‌ی کلید سراسری (جلسه ۲۰۲۶-۱۲-۰۶). سند اجرا:
plan `.kilo/plans/1796592599975-account-prefix-plan.md`. پیاده‌سازی: ۲۰۲۶-۱۲-۰۷
(فاز A بک‌اند موازی با نردبان، فاز B فرانت‌اند + docs پس از آن).

## ۱. زمینه — چرا

قاعده‌ی D3 (Docs/22): یوزرنیم VPN = نام کاربری پنل مالک + پسوند. ایده ۴ می‌خواهد
«پیشوند اکانت» را از نام کاربری پنل جدا کند تا ادمین بتواند namespace آینده‌ی یک
کاربر را کنترل کند — و تا **حذف پیشوند** ابزار توقفِ ساختِ اکانت جدید برای همان
کاربر باشد، بدون دست‌زدن به Type نردبان. ضمناً هیچ کلید سراسریِ قطعِ ساخت اکانت
وجود نداشت: هر کاربر فعالِ دارای دسترسی مالی می‌توانست اکانت جدید بخرد (خرید اول +
اضافی؛ گیت‌ها فقط D11 و پرداخت). کلید `AllowNewAccount` همان دمِ خروج اضطراری فروش
است.

## ۲. تصمیم‌ها

### D1 — فضای نام مالک اکانت ✅

یوزرنیم VPN جدید = `owner.AccountPrefix` + پسوندِ `[a-zA-Z0-9_-]*`، ≤ ۳۲، یکتای
سراسری — همان D3 با پایه‌ی جدید. اکانت‌های موجود نام خود را نگه می‌دارند (تغییر نام
اکانت‌های Radius/x-ui اساساً ممنوع/خارج دامنه)؛ تغییر پیشوند فقط اکانت‌های آینده را
تحت تأثیر می‌گذارد.

### D2 — گیت متعامد با نردبان ✅

ساخت اکانت جدید (مسیر self و ازطرف) سه گیت صدور دارد، به این ترتیب: **نردبان** (actor
باید `Type ≥ AccountCreator` باشد — Docs/40 D5) → **کلید سراسری** (اگر actor ادمین
نیست و `AllowNewAccount` خاموش است — D10) → **پیشوند مالک** (target باید پیشوند
داشته باشد). گیت پیشوند «مالک» را می‌گیرد نه actor: ادمینِ دارای پیشوند هم برای
هدفِ بی‌پیشوند رد می‌شود. `Estimate` شاخه‌ی بدون اکانت و `suggest-username` همین
گیت‌ها را آینه می‌کنند (Docs/34: تخمین = خرید؛ endpoint مقاوم).

### D3 — پیش‌فرض کاربر جدید = نام کاربری پنل؛ ردیف‌های موجود backfill نمی‌شوند ✅

ثبت‌نام وب، `Create` (ادمین/مدیر) و seeder مستقرکننده برای **کاربر جدید**
`AccountPrefix = Username` را می‌نویسند. بلوک گاردشده‌ی `PanelUser.sql` فقط ستون را
اضافه می‌کند و ردیف‌های موجود را پر نمی‌کند: پیشوندشان NULL می‌ماند تا ادمین برای
همان کاربر `set-prefix` بزند. **NULL** (هرگز ست‌نشده یا پاک‌شده) = توقف ساخت اکانت
جدید برای آن کاربر.

### D4 — ماتریس ویرایش: فقط ادمین ✅

`set-prefix` فقط ادمین (`RequireAdmin`)؛ گاردهای `EnsureNotSelf`/`EnsureNotAdmin`
هم‌الگوی `set-type`/`set-owner`. مدیر برای وابسته‌اش از ادمین می‌خواهد — اما
پیش‌فرضِ Create (= نام کاربری وابسته) فراهم‌آوری مدیر را سالم نگه می‌دارد. History
برای هر انتقال (تنظیم/تغییر/حذف؛ پیام حذف شامل «ساخت اکانت جدید مسدود می‌شود»).
کش target-area پیشوند ندارد → `InvalidateTargetArea` لازم نیست.

### D5 — اعتبارسنجی و یکتایی ✅

`VARCHAR(18)`، الگوی `^[a-zA-Z][a-zA-Z0-9_-]{1,16}[a-zA-Z0-9]$` (۳..۱۸، حرف‌آغاز) —
پنجره‌ای که الگوی نام کاربری پنل (۵..۱۸) را می‌پوشاند؛ یعنی پیش‌فرض کاربر جدید
(= یوزرنیمِ پنل) همیشه validate می‌شود. ایندکس یکتای
فیلترشده‌ی `UK_PanelUser_AccountPrefix WHERE AccountPrefix IS NOT NULL` (الگوی
Email/Mobile): پیشوندِ setشده متعلق به یک کاربر، NULL برای هر تعداد (حالت فریز).
`IsPrefixTaken(prefix, exclude_id)` در Application چک دوستانه‌ی 409 را می‌دهد؛ ایندکس
پنجره‌ی TOCTOU را می‌بندد. پیشوندِ برابرِ یک یوزرنیم VPN موجود مجاز است (۴۰۹ فقط
برای تکرارِ پیشوندِ کاربرِ دیگر).

### D6 — تسویه prefix-محور نمی‌شود ✅

`PurchaseNewAccount` فقط shape (حرف‌آغاز، charset، ≤ ۳۲ —
`AccountBusiness.ValidateVpnUsernameShape`) و یکتایی سراسری را چک می‌کند؛ نه
«شروع با پیشوند» و نه گیت NULL و نه کلید سراسری — تغییر/حذف پیشوند در میانه‌ی عمرِ
فاکتورِ معوقِ NewAccount نباید تحویلِ پول‌خورده‌شده را بشکند (گیت‌ها و قاعده‌ی پایه
فقط در صدور). اکشن فاکتور همان `n|{vpn}t|{owner}o|{realm}r` است — یوزرنیم کامل +
owner پنلی؛ قرارداد تغییر نمی‌کند.

### D7 — فضای نام مخلوط پذیرفته ✅

یک کاربر می‌تواند اکانت‌هایی با قاعده‌ی قدیمی (پایه = یوزرنیم پنل) و اکانت‌های
جدید (پایه = پیشوند) داشته باشد. هم‌ارزِ پذیرشِ overlap فعلی D3؛ یکتایی سراسریِ اسم
همچنان حرف آخر است.

### D8 — مدل‌ها: پیشوند سیم می‌رود، بولی مشتق اصلاح می‌شود ✅

`accountPrefix` به `UserModel`/`UserRowModel` (login، get-user، لیست ادمین) اضافه
شد؛ بولی مشتق نردبان اصلاح شد:
`canCreateAccount = Type ≥ AccountCreator && AccountPrefix != null` — منبع واحد
بک‌اند، فرانت بازپیاده نمی‌کند. ~~فرم new-account فقط برای خودِ actor است؛
Docs/38~~ — **اصلاح Docs/44 (۲۰۲۶-۱۲-۰۹): همان فرم برای target خارجی هم باز
می‌شود** (گیت actor: `isManager` + معافیت ادمین از فریز؛ prepend و پایهٔ
پیشنهاد = پیشوندِ target که از Docs/44 D3 روی wire می‌رسد) و `TargetModel`
نیز `accountPrefix` می‌برد. مدال جزئیات کاربر پیشوند را (یا «—») در بخش
access نمایش می‌دهد.

### D9 — قرارداد سیم بدون تغییر؛ فرانت suffix می‌نویسد ✅

`suggest-username` و `new-account` همچنان یوزرنیم **کامل** می‌فرستند/برمی‌گردانند؛
فرانت برای نمایش، پیشوند را از اسم جدا می‌کند و هنگام submit دوباره `prefix +
suffix` می‌سازد. فیلد یوزرنیمِ فرم تمدید: prepend `cInputGroupText` = پیشوند (slot
ساخته‌شده‌ی Docs/38 فاز ۱ سرانجام منبع گرفت) + ورودیِ فقط-پسوند.

### D10 — کلید سراسری `ManagementOptions:AllowNewAccount` ✅

bool، **پیش‌فرض خاموش** (posture «release اول خاموش» — الگوی `AllowRegistration`
Docs/20 D11؛ تغییر از کانفیگ + restart). وقتی خاموش باشد صدور اکانت جدید (خرید اول
و اضافی، self و ازطرف) برای **هر actor غیرادمین** رد می‌شود («فریز فروش»:
self-service و ساختِ مدیر برای وابسته‌ها). ادمین همیشه مجاز می‌ماند (ابزار مدیریتی —
server: `actor.Type != Admin`؛ فرم تمدید همین را آینه می‌کند: `allowNewAccount ||
isAdmin`). تمدید اکانت‌های موجود، top-up و تسویه‌ی فاکتورهای صادرشده هرگز گیت
نمی‌شوند. افشای کلید مثل `AllowRegistration` از مسیر عمومیِ `GET
/api/basics/app-config` (`AppConfigModel`/`AppConfig` — فلگ غیرحساس)؛ فرم تمدید حالت
new-account را فقط با `canCreateAccount` (سطح کاربر) **و** `allowNewAccount` (سطح
اپ) باز می‌کند — دو منبع جدا، هرکدام تک‌منبعِ لایه‌ی خود.

## ۳. رابط‌ها و داده

- `POST /api/user/set-prefix` (`SetPrefixRequest { Target, Prefix? }`؛ Prefix خالی/NULL
  = پاک‌کردن) — `AdminPolicy`؛ پیام‌های دوستانه‌ی فارسی + 409 یکتایی.
- `GET /api/basics/app-config` → `allowNewAccount` جدید.
- `PanelUser` (Docs/09): ستون `AccountPrefix VARCHAR(18) NULL` + ایندکس فیلترشده‌ی
  یکتا؛ بلوک گاردشده ستون را اضافه می‌کند و backfill ندارد، بعدش CREATE INDEX.
- کانفیگ: `Backend/Portal/appsettings.json` → `false`؛
  `appsettings.Development.json` و `Backend/Tests/appsettings.json` → `true`؛
  `ManagementOptionsMoq` → `true` (تست‌های NewAccount سبز بمانند — الگوی دقیقِ
  `AllowRegistration`). bool با default است → در `RequiredSettingsGuard` کلید الزامی
  نیست.

## ۴. تست‌ها

ماتریس کلید سراسری (`PlanApplicationTest.NewAccount_GlobalFreezeMatrix`)، ماتریس گیت
پیشوند (`NewAccount_OwnerPrefixGateMatrix`)، تسویه‌ی mid-flight
(`SettleNewAccount_DeliversDespiteTheOwnersPrefixChangedMidFlight`)، ماتریس SetPrefix
(unit: `UserManagementApplicationTest`؛ scenario HTTP:
`UserManagementTest.SetPrefix_MatrixAndTheNewAccountGate`)، مهاجرت واقعی DB
(`AccountPrefixMigrationTest` — rewind + اجرای همان اسکریپت + NULL ماندن ردیف‌های موجود/ایندکس)،
`ValidateAccountPrefix`/shape در `AccountBusinessTest`، پیش‌فرض ثبت‌نام در `AuthAppTest`،
آینه‌ی app-config در `BasicsApplicationTest`، و specs فرانت (split/compose، فریز،
مدال set-prefix، فکت ششم کارت). ردیف‌ها در Docs/18 §4.

## ۵. باز

- ستون/فیلتر پیشوند یا نشان «بدون پیشوند» در لیست کاربران ادمین — **پیشنهاد اختیاری
  محصولی** (این کاربران از خرید اکانت جدید مسدودند و ادمین باید ببیندشان؛ تصمیم
  جدا).
- گزارش‌گیری دوره‌ای «کاربران بی‌پیشوند» برای ادمین (الان فقط از طریق مدال جزئیات
  دیده می‌شود).
