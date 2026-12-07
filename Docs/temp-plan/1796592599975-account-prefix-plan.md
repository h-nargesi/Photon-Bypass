# پیشوند اکانت + کلید سراسری ساخت اکانت — بخش دوم ایده‌ی ۴ (IDEAS.md:127)

> تصمیم‌های تأییدشده با کاربر (جلسه ۲۰۲۶-۱۲-۰۶). **پیش‌نیاز: پلن نردبان نوع کاربر (`.kilo/plans/1796586603218-user-type-ladder.md`)** — بک‌اندِ نردبان land شده (569027c + f2130a6: اسکیما + کل تبدیل بک‌اند/Portal/تست‌های بک‌اند)؛ فرانت‌اند و docs آن در همین worktree در دست اجراست. **اجرای این پلن دو فازی است** (بخش «زمان‌بندی و موازی‌سازی»). اجرا با کامیت‌های موضوعی، مستندات همراه کد.

## زمینه

ایده ۴ دو بخش دارد؛ نردبان نوع کاربر در حال اجراست و **باقیِ ایده ۴ همین فیلد «پیشوند اکانت»** است: «اگر کاربر این پیشوند را نداشته باشد، حتی اگر نوع آن کاربر این اجازه را داده باشد، نمی‌تواند اکانت جدید بسازد.»

امروز قاعده‌ی D3 (Docs/22): یوزرنیم VPN = **نام کاربری پنل مالک** + پسوند اختیاری (`[a-zA-Z0-9_-]*`)، ≤ 32، یکتای سراسری (`AccountBusiness.ValidateVpnUsername` / `SuggestVpnUsernameSequence` / `VpnAccountRepository.SuggestUsername`). این تغییر **پایه را از نام کاربری پنل به پیشوندِ حساب مالک** عوض می‌کند — UI جای آن را از قبل دارد (Docs/38 فاز ۱: slot ساختری prepend در فیلد یوزرنیمِ فرم تمدید). نام اکانت‌های موجود تغییر نمی‌کند (immutable روی سرورهای Radius/x-ui).

ضمناً در production فعلی (develop) **هیچ کلید سراسری قطعِ ساخت اکانت وجود ندارد** — هر کاربر فعالِ دارای دسترسی مالی می‌تواند اکانت جدید بخرد (خرید اول + اضافی؛ گیت‌ها فقط D11 و پرداخت). خواسته‌ی جدید کاربر (جلسه ۲۰۲۶-۱۲-۰۶): کلید سراسریِ غیرفعال‌سازی، در همین تغییر کنار گیت per-user.

## تصمیم‌ها (تأییدشده)

1. **فضای نام مالک اکانت**: یوزرنیم VPN جدید = `owner.AccountPrefix` + پسوند، ≤ 32، یکتای سراسری — همان D3 با پایه‌ی جدید. اکانت‌های موجود نام خود را نگه می‌دارند؛ تغییر پیشوند فقط اکانت‌های آینده (فضای نام مخلوط برای یک کاربر پذیرفته — هم‌ارز پذیرش overlap فعلی D3).
2. **گیت ساخت اکانت جدید = مالکِ اکانت باید پیشوند داشته باشد** (مسیر self و ازطرف). با نردبان متعامد: actor باید `Type ≥ AccountCreator` باشد (پلن نردبان D5) **و** مالکِ هدف پیشوند داشته باشد. Estimate همان گیت را آینه می‌کند (Docs/34: تخمین = خرید).
3. **پیش‌فرض = نام کاربری پنل** در ثبت‌نام وب، `Create` (ادمین/مدیر) و seeder؛ مهاجرت backfill همه‌ی کاربران فعلی را `AccountPrefix = Username` می‌کند. رفتار فعلی ۱:۱ حفظ می‌شود، قیف خرید سایت سالم می‌ماند؛ NULL فقط حاصلِ پاک‌کردنِ آگاهانه‌ی ادمین است (= توقف ساخت اکانت جدید برای آن کاربر بدون دست‌زدن به Type). قفلِ کاربران فعلی از نردبان تأمین شده (همه Customer).
4. **تنها ادمین** می‌تواند پیشوند را تنظیم/تغییر/خالی کند (`set-prefix`؛ گاردهای `EnsureNotSelf`/`EnsureNotAdmin` هم‌الگوی `SetRole`/`SetOwner`). مدیر برای وابسته باید از ادمین بخواهد (پیش‌فرضِ = نام کاربری وابسته، فراهم‌آوریِ مدیر را نگه می‌دارد).
5. **اعتبارسنجی**: `VARCHAR(18)`، الگوی `^[a-zA-Z][a-zA-Z0-9_-]{1,16}[a-zA-Z0-9]$` (۳..۱۸، حرف‌آغاز) — پنجره‌ای که نام کاربری پنل (۵..۱۸) را می‌پوششاند. ایندکس یکتای فیلترشده‌ی `UK_PanelUser_AccountPrefix WHERE AccountPrefix IS NOT NULL` (پیش‌فرض=یوزرنیمِ پنل ذاتاً یکتاست؛ ستِ دستی با چک دوستانه‌ی 409 در Application + ایندکس که TOCTOU را می‌بندد).
6. **تسویه prefix-محور نمی‌شود**: در `PurchaseNewAccount` فقط charset/طول/یکتایی چک می‌شود، نه «شروع با پیشوند» و نه گیتِ NULL — تغییر/حذف پیشوند در میانه‌ی عمرِ فاکتورِ معوقِ NewAccount نباید تحویلِ پول‌خورده‌شده را بشکند. گیت و قاعده‌ی پایه فقط در صدور (`NewAccount`/`Estimate`).
7. **مدل‌ها**: `accountPrefix` به `UserModel`/`UserRowModel` (و login/get-user)؛ بولی مشتق نردبان اصلاح شود: `canCreateAccount = Type ≥ AccountCreator && AccountPrefix != null` (منبع واحد بک‌اند؛ فرانت گیت را بازپیاده نمی‌کند — فرم new-account فقط برای خودِ actor است، پس پیشوند خودش کافی است).
8. **قرارداد سیم بدون تغییر**: `suggest-username` و `new-account` همچنان یوزرنیمِ **کامل** می‌فرستند/برمی‌گردانند؛ فرانت برای نمایش، پیشوند را از اسم جدا می‌کند و هنگام submit دوباره `prefix + suffix` می‌سازد.
9. **کلید سراسریِ `ManagementOptions:AllowNewAccount`** (bool، **پیش‌فرض خاموش** — هم‌الگوی `AllowRegistration` و posture «release اول خاموش» Docs/20 D11؛ تغییر از کانفیگ + restart): وقتی خاموش باشد صدور اکانت جدید برای **هر actor غیرادمین** رد می‌شود («فریز فروش»: خرید اول/اضافیِ self-service و ساختِ مدیر برای وابسته‌ها). ادمینِ ازطرف همیشه مجاز می‌ماند (ابزار مدیریتی). تمدید اکانت‌های موجود، top-up و بقیه‌ی جریان‌های پولی لمس نمی‌شوند. Estimate همان گیت را آینه می‌کند (Docs/34). گیت‌های NewAccount به‌ترتیب: Type نردبان (پلن نردبان D5) → کلید سراسری (اگر actor ادمین نیست) → پیشوند مالک.
10. **افشای کلید به فرانت**: مثل `AllowRegistration` از مسیر عمومی `GET /api/basics/app-config` (`AppConfigModel`/`AppConfig` + `AppConfigService` — الگوی login/register). فلگ غیرحساس است؛ عمومی بودنش مشکلی ندارد. فرم تمدید: حالت new-account فقط وقتی `canCreateAccount` (سطح کاربر) **و** `allowNewAccount` (سطح اپ) — دو منبع جدا، هرکدام تک‌منبعِ خودش.

## فرض‌های اجرایی (در بازبینی PR پرچم شوند)

- فیلد جدا در فرم ساخت کاربر اضافه نمی‌شود (پیش‌فرض کافی است؛ ست دستی از منوی ⋮).
- پیشوندِ برابرِ یک یوزرنیم VPN موجود مجاز است (فقط اسمِ لختِ پیشنهادی ممکن است 409 بدهد؛ 409ِ insert-time حرف آخر است).
- کش target-area پیشوند ندارد → `InvalidateTargetArea` برای `set-prefix` لازم نیست؛ History می‌نویسد.
- **شماره مستند**: Docs/40 روی develop توسط user-picker گرفته شده و پلن نردبان هم «Docs/40» گفته — سند نردبان و این سند در زمان نوشتن docs شماره‌ی آزاد بعدی می‌گیرند (احتمالاً 41/42؛ **هنگام اجرا چک شود**) و commentهای «Docs/40» موجود در کد نردبان باید با شماره‌ی نهایی هم‌راستا شوند.
- فیکسچرهای ساخت کاربر (mock + scenario + seederها) باید `AccountPrefix = Username` ست کنند وگرنه گیت، تست‌های موجودِ NewAccount را می‌شکند.
- **مقادیر کانفیگ `AllowNewAccount`**: `Backend/Portal/appsettings.json` → `false` (پیش‌فرض release اول)؛ `appsettings.Development.json` و `Backend/Tests/appsettings.json` و `ManagementOptionsMoq` → `true` (تست‌های موجودِ NewAccount سبز بمانند — الگوی دقیقِ `AllowRegistration`). bool با default است → در `RequiredSettingsGuard` کلید الزامی نیست.

## کارها (به این ترتیب؛ هر گام = کامیت موضوعی)

### ۱. اسکیما + دامنه + مهاجرت — فاز A
- `Database/LocalDatabase/PanelUser.sql`: ستون `AccountPrefix VARCHAR(18) NULL` در CREATE + بلوک گاردشده‌ی یک‌باره (الگوی Docs/09): ADD ستون، `UPDATE PanelUser SET AccountPrefix = Username WHERE AccountPrefix IS NULL`، سپس ایندکس یکتای فیلترشده (گارد `sys.indexes`). گزارش پیش از استقرار: یوزرنیم‌های > 18 کاراکتر (باید 0 — backfill بدون truncate).
- `PanelUserEntity`: پراپرتی `AccountPrefix` (string?).
- `AccountBusiness`: `ValidateAccountPrefix` جدید؛ `ValidateVpnUsername` پارامترش معنای «پایه/پیشوند» می‌گیرد (بدنه همان)؛ `SuggestVpnUsernameSequence` بدون تغییر. `VpnAccountRepositoryMoq` هم‌ردیف.
- تست سناریوی DB کنار `ReceiptReviewRepositoryTest` (tier Mssql/Vm): backfill → همه prefix = username؛ ایندکس یکتا ردِ تکراری را نقض کند.

### ۲. لایه‌ی Application — فاز A
- `PlanApplication`:
  - `NewAccount` و `Estimate` (شاخه‌ی بدون اکانت): گیت `owner.AccountPrefix == null` با پیام دوستانه («برای ساخت اکانت جدید، ادمین باید برای این کاربر پیشوند اکانت تعیین کند!»).
  - گیت کلید سراسری (تصمیم ۹) کنار `EnsureCanCreateAccount(actor)` موجود (پلن نردبان): `actor.Type != Admin && !Options.Value.AllowNewAccount` → UserException دوستانه («ساخت اکانت جدید در حال حاضر غیرفعال است!»)؛ تزریق `IOptions<ManagementOptions>` به `PlanApplication`.
  - `ResolveNewUsername`: پایه = `owner.AccountPrefix!` (پس از گیت).
  - `PurchaseNewAccount` (تسویه): مسیر جدا که فقط charset/طول/یکتایی را چک می‌کند (تصمیم ۶) — یوزرنیمِ فاکتور معتبرِ issue‌شده است. **تسویه هیچ‌کدام از گیت‌های صدور (کلید/پیشوند) را دوباره نمی‌گیرد** — پول گرفته شده.
  - `SuggestUsername()`: پایه = `actor.AccountPrefix`؛ خطای دوستانه اگر NULL؛ (کلید/Type هم چک شود — endpoint مقاوم).
- `ManagementOptions`: `AllowNewAccount` (bool، default false، doc-comment هم‌سبک `AllowRegistration`). `BasicsApplication`/`AppConfigModel`: فیلد `AllowNewAccount` به app-config اضافه شود.
- `UserManagementApplication`: `SetPrefix(target, prefix?)` — فقط ادمین؛ `ValidateAccountPrefix`؛ چک یکتایی (متد رپو مثل `IsPrefixTaken`، exclude خود هدف)؛ History (تنظیم/تغییر/حذف — پیامِ حذف شامل «ساخت اکانت جدید مسدود می‌شود»).
- `Create` و `AuthApplication.Register` و `AdminSeeder`: `AccountPrefix = Username` (کنار Type نردبان).
- `PanelUserRepository`: `IsPrefixTaken`؛ `SearchUsers`/پروجکشن‌ها ستون را بیفزاید. مدل‌ها: `UserModel`/`UserRowModel` + `accountPrefix`؛ اصلاح `canCreateAccount` (تصمیم ۷).

### ۳. API + فرانت — endpoint/DTO فاز A؛ فرانت فاز B (بعد از اتمام نردبان)
- `Backend/Portal`: `POST /api/user/set-prefix` — Request DTO یک کلاس per فایل (`SetPrefixRequest { Target, Prefix? }`؛ خالی = پاک‌کردن). `users.service` فرانت: `setPrefix`.
- `users.component`: اکشن «پیشوند اکانت…» در منوی ⋮ (فقط ادمین) → مدال الگوی C (cLabel + cFormControl با `ltr`، اعتبارسنجی ۳..۱۸ و pattern) + `c-callout` هشدارِ خالی‌کردن = مسدودی ساخت اکانت جدید (Docs/38 D1/D4). نمایش پیشوند در مدال جزئیات کاربر (یا «—»).
- `renewal.component`: حالت new-account فقط با `canCreateAccount` از مدل **و** `allowNewAccount` از `AppConfigService` (الگوی dashboard/login؛ فیلد به `AppConfig` فرانت اضافه شود)؛ فیلد یوزرنیم: prepend `cInputGroupText` = پیشوند (slot Docs/38 فاز ۱ سرانجام منبع می‌گیرد)، ورودی **فقط پسوند**، submit ترکیب `prefix + suffix`، پاسخ suggest-username برای نمایش از پیشوند جدا شود. ترجمه‌ها: «پیشوند اکانت».

### ۴. تست‌ها + مستندات — تست‌های بک‌اند فاز A؛ specs فرانت و docs فاز B
- به‌روزرسانی: `AccountBusinessTest` (ValidateAccountPrefix؛ پایه‌ی پیشوند)، `PlanApplicationTest` (پیشنهاد از پیشوند؛ گیت NULL در NewAccount/Estimate؛ تسویه بدون چک پایه؛ mid-flight تغییر پیشوند → settle سبز)، `UserManagementTest` (SetPrefix)، `AuthAppTest`/register (پیش‌فرض)، `BasicsApplicationTest` (AllowNewAccount در app-config)، `users.component.spec.ts`، `renewal.component.spec.ts` (prepend + suffix-only + compose؛ assertion فعلی مقدار input = اسم کامل باید عوض شود).
- جدید: ماتریس `SetPrefix` (ادمین ✓، مدیر/خودکار ✗، self/Admin-account ✗؛ یکتایی 409؛ حذف → گیت NewAccount فعال)؛ **ماتریس کلید سراسری** (خاموش: AccountCreator/Manager برای خود و وابسته رد، ادمین ازطرف مجاز، تمدید/top-up سبز، estimate آینه؛ روشن: مثل قبل)؛ سناریوی مهاجرت (گام ۱).
- مستندات: سند تصمیم جدید «پیشوند اکانت + کلید سراسری» (شماره‌ی آزاد بعدی — فرض‌های اجرایی) با: فضای نام مالک، گیت متعامد با نردبان، پیش‌فرض=یوزرنیم + backfill، ماتریس ادمین‌سای، تسویه بدون چک پایه، mixed-namespace پذیرفته، **کلید `AllowNewAccount` (دامنه فریز فروش، ادمین‌مستثنا، پیش‌فرض خاموش، مسیر کانفیگ/app-config)**؛ اصلاح IDEAS.md ایده ۴ (سطر 127 → ✅ + لینک سند)؛ به‌روزرسانی AGENTS.md (ردیف قرارداد D3: پایه = `PanelUser.AccountPrefix`)، Docs/03 (شرح `VpnAccount.Username`)، Docs/09، Docs/08 (set-prefix + app-config)، Docs/22 (اصلاحیه‌ی D3)، Docs/38 §5 فاز ۱ (slot منبع گرفت)، Docs/18 §4، و سند نردبان (cross-link متقابل).

## زمان‌بندی و موازی‌سازی (وضعیت ۲۰۲۶-۱۲-۰۶، شب)

نردبان تا این لحظه: گام‌های ۱–۲ land شده (`569027c` اسکیما + `f2130a6` کل بک‌اند/Portal/تست‌های بک‌اند — شامل `PanelUserType`، `set-type`، گیت‌های `NewAccount`/`Estimate`، مدل‌ها و بولیِ `canCreateAccount`)؛ **باقی‌مانده‌ی نردبان فقط فرانت‌اند + docs است** (در همین worktree در دست اجرا: `users.component.ts`، `users.service.ts`، `user-row.ts`، `user-info.ts`، `role-guards.ts`، `user-servcie.ts` uncommitted؛ سپس renewal/dashboard فرانت + specs + سند نردبان + AGENTS/Docs/IDEAS).

پس این پلن **دو فازی** اجرا می‌شود:

- **فاز A — از همین حالا، موازی با session نردبان، بدون هیچ برخورد فایلی**: گام ۱ (اسکیما/دامنه) + گام ۲ (Application) + نیمه‌ی بک‌اندِ گام ۳ (`set-prefix` endpoint + Request DTO) + تست‌های بک‌اندِ گام ۴ (`AccountBusinessTest`/`PlanApplicationTest`/`UserManagementTest`/`AuthAppTest`/`BasicsApplicationTest` + سناریوی مهاجرت). فایل‌های این فاز هیچ‌کدام در ردپای باقی‌مانده‌ی نردبان نیستند.
- **فاز B — فقط بعد از اتمام کامل session نردبان**: نیمه‌ی فرانتِ گام ۳ (users منو/مدال، renewal form، app-config فرانت) + specs فرانتِ گام ۴ + **تمام کارهای docs** (IDEAS.md ایده ۴، AGENTS.md، Docs/18 و… هر دو پلن می‌نویسند؛ docs آخرین قلم هر دو است).

قواعد اجرای فاز A:
- فایل‌های uncommitted فرانتِ نردبان (شش فایل بالا) و renewal/dashboard فرانت دست نخورند؛ کامیت‌های فاز A روی `small-wakeboard` بین کامیت‌های نردبان می‌نشینند (هر کامیت موضوعیِ خودش را دارد).
- اعتبارسنجی فاز A فقط بک‌اند است (`dotnet build` + تست‌های فیلترشده) — **`yarn test` فاز A معیار نیست**: working tree حاوی ویرایش‌های نیمه‌کاره‌ی فرانتِ نردبان است و ممکن است موقتاً قرمز باشد.
- اگر session نردبان در حین کار فرانت‌اش فایل بک‌اندی را فیکس کند، فاز A یک rebase کوچک می‌خواهد — در بازبینی PR پرچم شود.

## اعتبارسنجی

فاز A (بک‌اند):

```bash
dotnet build Backend/Photon-Bypass.sln
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm&Prerequisite!=Mssql'
```

فاز B (کامل — لازم قبل از پایان کل پلن):

```bash
DOTNET_USE_POLLING_FILE_WATCHER=true dotnet test Backend/Photon-Bypass.sln
cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless
yarn check-theme
```

## استقرار / خطرها

- ترتیب: SQL batch (deploy.sh) اول، publish بعد — بلوک گاردشده idempotent؛ گزارش پیش از اجرا: یوزرنیم‌های > 18 و کاربران بی‌پیشوند پس از مهاجرت (هر دو باید 0).
- **تغییر رفتار در استقرار (عمدی)**: `AllowNewAccount=false` پیش‌فرض — کاربران self-service موجود از لحظه‌ی deploy اکانت جدید نمی‌سازند (همان فریز خواسته‌شده)؛ ادمین برای بازکردن فروش کلید را در کانفیگ true کند (restart). دقت: publish اولِ release بدون کلید در `private/secrets.json`، default خاموش اعمال می‌شود.
- ریسک اصلی: تغییر معنایی `ValidateVpnUsername`/`SuggestUsername` در همه‌ی مسیرها (redgrep کامل `SuggestUsername`/`ValidateVpnUsername`/`owner.Username`) و فیکسچرهایی که کاربر بدون پیشوند می‌سازند.
- تداخل هم‌زمانی: از قواعد فاز Aِ بخش «زمان‌بندی و موازی‌سازی» پیروی شود — فایل‌های فرانتِ در-دست-اجرا‌ی نردبان دست نخورند تا session آن تمام شود.

## خارج از دامنه

- فیلد پیشوند در فرم ساخت کاربر؛ تغییر نام اکانت‌های موجود؛ خودکارکردن prefix در نمای self.
- ستون/فیلتر پیشوند یا نشان «بدون پیشوند» در لیست کاربران ادمین — **پیشنهاد اختیاری محصولی** (این کاربران از ساخت اکانت مسدودند و ادمین باید ببیندشان؛ تصمیم جدا).
- باقیِ موارد بازِ پلن نردبان و Docs/30 slice 3.

## سؤال باز جهت نهایی‌شدن

هیچ — تصمیم‌های معنایی با کاربر تأیید شده: فضای نام مالک، پیش‌فرض=یوزرنیمِ پنل + backfill همه، ماتریس ویرایش ادمین‌سای، و کلید سراسری `AllowNewAccount` (دامنه‌ی فریز فروش با مستثنای ادمینِ ازطرف + پیش‌فرض خاموش). جزئیات باقی (پنجره اعتبارسنجی، ایندکس فیلترشده، رفتار تسویه، مسیر app-config) از قراردادهای موجود پیروی می‌کنند.
