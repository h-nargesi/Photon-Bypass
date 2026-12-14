# Docs/19-deploy-runbook.md — ران‌بوک اولین انتشار روی هاست Plesk (FTP دستی + secrets.json)

> **English summary**: Deployment runbook (first release; published 2026-11-29 — since then every release re-applies the same idempotent batch, and a change to an existing database ships as a guarded block inside its script, see Docs/09 "مهاجرت داده"). Flow: (1) generate all production secrets from scratch; (2) create `private/secrets.json` in the Plesk vhost (outside the web root; loaded per-key over `appsettings.json` by `AddPleskPrivateSecrets`, required-key presence enforced in every environment by `RequiredSettingsGuard`); (3) install the MSSQL database from scratch and create the admin account with the operator's real password via `Scripts/deploy.sh db` (DeployCli — no seeded admin exists); (4) stop the site from the Plesk panel, publish to `httpdocs/` via manual FTP — the `private/` folder is never overwritten — then restart it from the panel; (5) verify: site boots = guard green; a guard message = a required key is missing. Scope: manual FTP + manual Plesk stop/start only (no CI/CD, no Git deploy, no vault, no scripted app pool control). §4 also lists the pre-deploy checks of the idea-1 release (pricing groups).

> **فارسی**: ران‌بوک انتشار اول. این پنل هنوز منتشر نشده است؛ بنابراین هیچ چرخش/ابطال توکن و هیچ migration داده‌ای در کار نیست و همه secretهای پروداکشن در همین انتشار از صفر تولید می‌شوند.

## ۱. قاب‌بندی (تصمیم‌های تأییدشده)

- فایل پایه‌ی `appsettings.json` دیگر هیچ secretی ندارد؛ فیکسچرهای تستی فقط در `appsettings.Development.json` (و `Backend/Tests/appsettings.json` برای هاست تست) می‌مانند. گارد `RequiredSettingsGuard` حضور کلیدهای الزامی را در **همه‌ی environmentها** چک می‌کند (matching مقدار فیکسچر حذف شد — fixture کهنه باعث مرگ بی‌صدا‌ی rule می‌شد).
- مکانیزم ذخیره‌ی secret: فایل `secrets.json` در پوشه‌ی استاندارد `private` کنار `httpdocs` در vhost پلسک — خارج از web root، غیرقابل دانلود با URL، دست‌نخورده توسط deploy.
- روش deploy: آپلود دستی FTP + نصب دیتابیس و ساخت ادمین با `Scripts/deploy.sh` (فریم‌ورک migration وجود ندارد). توقف/راه‌اندازی سایت دستی از پنل Plesk.
- **اولین انتشار است**: دیتابیس از ابتدا با اجرای کل اسکریپت‌ها ساخته می‌شود؛ همه credentialها (کلید JWT، DB/ایمیل) تازه تولید می‌شوند.

## ۲. مکانیزم کانفیگ (چطور کار می‌کند)

| جزء | مکان | رفتار |
|---|---|---|
| لودر `AddPleskPrivateSecrets` | `Backend/Portal/Basical/PleskSecrets.cs`، فراخوان در `Program.cs` هر دو host (Portal/Admin) اولِ chain | اولین فایل موجود از `../private/secrets.json` یا `../../private/secrets.json` (نسبت به ContentRootPath) را با `AddJsonFile` اضافه می‌کند؛ **per-key روی appsettings.json اولویت می‌گیرد** و hierarchy جزئی کافی است (فایل فقط کلیدهای secret را داشته باشد). نبود هر دو = no-op (Development به appsettings برمی‌گردد). |
| گارد `RequiredSettingsGuard` | `Backend/Portal/Basical/RequiredSettingsGuard.cs`، فراخوان در `AddPortalServices` (`Backend/Portal/ServiceFactory.cs`) | presence-based، بدون تطبیق مقدار: در **همه‌ی environmentها** حضور `Issuer:Code` و `LocalDatabaseOptions:ConnectionString` الزامی است؛ بیرون Development سه rule ایمیل هم فعال می‌شود. startup با یک `InvalidOperationException` تجمعی متوقف می‌شود؛ پیام، کلید(های) مفقود + راه‌حل متناسب با environment (Development → `appsettings.Development.json`؛ غیر از آن → مسیرهای مورد انتظار `secrets.json`) را می‌دهد. |
| بایند دیتابیس | `BindValidateReturn<LocalDapperOptions>("LocalDatabaseOptions")` در `Backend/Infrastructure/ServiceFactory.cs` | کلاس `LocalDapperOptions` از سکشن یکپارچه‌ی `LocalDatabaseOptions` بایند می‌شود (قبلاً از نام کلاس می‌خواند و کلید `secrets.json` هرگز به options نمی‌رسید). `DeployCli`/`deploy.sh` همان نام کلید را می‌خوانند — بدون تغییر. |
| تلگرام شرطی | `Backend/OutSource/ServiceFactory.cs` | اعتبارسنجی سخت‌گیرانه‌ی `TelegramOptions` (DataAnnotations + `Proxy:Address`) فقط وقتی `SocialMediaOptions:Channel == Telegram` با `ValidateOnStart` اجرا می‌شود؛ کانال خاموش ⇒ بایند ساده بدون validation — بلوک غایب بوت را نمی‌شکند. |
| تست | `Backend/Tests/Facts/Portal/RequiredSettingsGuardTest.cs` و `Backend/Tests/Facts/Portal/PleskSecretsTest.cs` | گارد: کلیدهای الزامی غایب → throw با نام‌بردن همه + راه‌حل؛ همه حاضر → عبور؛ ایمیل غایب در Development → عبور؛ ایمیل غایب/غیرفعال/خالی در Production → نام‌بردن `EmailOptions:*` + wiring: `AddPortalServices` در Production با کانفیگ خالی throw می‌کند و در Development ثبت را کامل می‌کند. لودر: override با per-key و hierarchy جزئی؛ کاندید دوم برای app تودرتو؛ تقدم کاندید اول؛ no-op وقتی هیچ فایلی نیست. |

کلیدهای گارد (کلید ← شرط):

| کلید کانفیگ | محدوده‌ی environment | شرط |
|---|---|---|
| `Issuer:Code` | همه | نبودن/خالی بودن مقدار |
| `LocalDatabaseOptions:ConnectionString` | همه | نبودن/خالی بودن مقدار |
| `EmailOptions:Enabled` | فقط غیر Development | نبودن مقدار یا `false` بودن |
| `EmailOptions:Address` | فقط غیر Development | خالی/فاصله بودن |
| `EmailOptions:Password` | فقط غیر Development | خالی/فاصله بودن |

نکته‌ی environment: گارد presence در همه‌ی environmentها فعال است؛ ruleهای ایمیل فقط بیرون Development. اگر `ASPNETCORE_ENVIRONMENT` ست نشود، پیش‌فرض **Production** است و ruleهای ایمیل هم اجرا می‌شوند. تست‌های xUnit هاست را با `ASPNETCORE_ENVIRONMENT=Development` بوت می‌کنند (`Backend/Tests/Initializer/ServiceInitializer.cs`) و `WebApplicationFactory` هم به‌طور پیش‌فرض Development است.

## ۳. گام‌های انتشار

### (الف) تولید همه‌ی secretهای پروداکشن از صفر

1. **کلید امضای JWT** (`Issuer:Code`): رشته‌ی base64 تصادفی —
   ```bash
   openssl rand -base64 64
   ```
   معادل PowerShell:
   ```powershell
   $b = [byte[]]::new(64); [Security.Cryptography.RandomNumberGenerator]::Fill($b); [Convert]::ToBase64String($b)
   ```
   خروجی را یک‌جا (بدون شکستن خط) در `Issuer:Code` بگذارید.
2. **دیتابیس محلی MSSQL** (`LocalDatabaseOptions:ConnectionString`): دیتابیس `FastBypass` را با کاربر اختصاصی و پسورد قوی بسازید (نه کاربر تستی repo).
3. **Radius**: secret سراسری لازم ندارد — مسیر RadiusDesk فعلاً dormant است (غیراجرایی؛ Docs/16). هنگام فعال‌سازی واقعی، کانفیگ به‌صورت per-server از جدول `Server` (ستون رمزنگاری‌شده‌ی `Config`) سیم‌کشی می‌شود، نه از `secrets.json`.
4. **ایمیل** (`EmailOptions`): **الزامی** — کانال پیش‌فرض بازیابی/هشدار است (تلگرام اختیاری است و جایگزین اجباری ایمیل نمی‌شود)؛ پروداکشن بدون `Enabled: true` و credential صندوق واقعی بوت نمی‌شود (گارد).
5. **SSH/ServerBridge**: در صورت وجود credential پیش‌فرض در `ServerBridgeOptions`. (credential تک‌تک سرورها در جدول `Server` ذخیره می‌شود و از پنل وارد می‌شود؛ رمزنگاری at-rest آن: Docs/14 M12.)
6. **پرداخت/OVPN** (در صورت استفاده): `ManagementOptions:PaymentCards` (شماره کارت‌های واقعی) و `ManagementOptions:DefaultPrivateKeyOVpn`.
7. **تلگرام** (در صورت فعال‌سازی کانال — Docs/21): bot token واقعی از @BotFather، `BotUsername` بدون `@`، `OperationsChatId` (chat اپراتور — با `/start` گفتگو با بات به دست می‌آید) و `Proxy:Address` (+ Username/Password اختیاری؛ Bot API از سرور بدون پروکسی خروجی در دسترس نیست). فیکسچرهای تستی فقط در `appsettings.Development.json` هستند؛ در پروداکشن با `Channel: "Telegram"` اعتبارسنجی شرطی `ValidateOnStart` کامل بودن کلیدها را الزام می‌کند (Docs/21 §فعال‌سازی)؛ کلیدها فقط با نام در مستندات می‌آیند.

### (ب) ساخت `private/secrets.json`

در vhost پلسک (کنار `httpdocs`) پوشه‌ی `private` را بسازید (در اولین deploy وجودش را تأیید کنید؛ استاندارد پلسک است ولی اگر میزبان نساخته بود، با FTP همان‌جا بسازید) و فایل را **فقط با کلیدهای حاوی credential** بنویسید.

**منبع واحد قالب**: [`private/secrets.example.json`](../private/secrets.example.json) در repo — الگوی placeholder را از همان فایل کپی و مقادیر واقعی را جای‌گزین کنید؛ مقادیر واقعی هرگز در repo/مستندات نمی‌آیند و فقط در `private/secrets.json` واقعی می‌نشینند (که با الگوی `**/private/secrets.json` در `.gitignore` بسته شده است). هر تغییر آینده‌ی قالب باید همین فایل نمونه را ویرایش کند؛ این سند دیگر کپی inline نگه نمی‌دارد تا drift تکرار نشود.

در صورت نیاز بخش‌های `ServerBridgeOptions` و `ManagementOptions` (فقط فیلدهای credential) را به همان شکل اضافه کنید. بقیه‌ی کلیدها از `appsettings.json` منتشرشده خوانده می‌شوند؛ `EmailOptions` عمداً در `appsettings.json` کامیت نمی‌شود و کامل در `secrets.json` می‌آید (`Enabled: true` + credential). کلید عملیاتی `EmailOptions:MaxSendsPerHour` (سقف لغزان یک‌ساعته‌ی سراسری ارسال — پیش‌فرض ۵۰۰، صفر/منفی = نامحدود؛ شیر ایمنی در برابر فال‌بک انبوه به ایمیل هنگام قطع کانال سوشال) secret نیست و اگر سرور SMTP شما سقف ساعتی دیگری دارد، همین‌جا override کنید. بلوک تلگرام فقط اگر کانال فعال می‌شود لازم است: با `Channel: "Telegram"` اعتبارسنجی شرطی startup کامل بودن `BotToken/BotUsername/Proxy:Address/OperationsChatId` را الزام می‌کند (Docs/21 §فعال‌سازی)؛ بدون آن کانال `None` می‌ماند (no-op) و بلوک لازم نیست.

### (ج) نصب دیتابیس از ابتدا + ساخت ادمین (پیش از بالا آوردن app)

روی MSSQL پروداکشن، `Scripts/deploy.sh` کل batch را با ترتیب وابستگی FK و fail-fast اجرا می‌کند و در اولین اجرا ساخت ادمین را هم پیش می‌برد:

```bash
Scripts/deploy.sh db --secrets /path/to/secrets.json   # کپی محلی private/secrets.json
# یا با پارامترهای صریح:
Scripts/deploy.sh db -S <mssql-host> -U <login> -P '<password>'
```

1. فایل `Database.sql` ابتدا بدون initial-catalog اجرا می‌شود (بافت master برای `CREATE DATABASE`؛ ساخت دیتابیس `FastBypass`)؛ ۱۶ اسکریپت بعدی هرکدام با هدر `USE FastBypass` می‌آیند. ترتیب در `MANIFEST` داخل اسکریپت ثابت است و **گارد manifest** هر فایل `.sql` فهرست‌نشده در `Database/LocalDatabase/` را با نام فایل abort می‌کند.
2. مجموعه idempotent است و هر release همان batch را دوباره اجرا می‌کند: ساخت جدول‌ها با `CREATE IF NULL` ادغام شده‌اند، و از release ایده ۱ هر تغییر روی دیتابیس موجود یک بلوک **guard یک‌باره** در خود اسکریپت است (فهرستش در [Docs/09](09-database.md) «مهاجرت داده»؛ ترتیب کامل: `Database/LocalDatabase/README.md`). ویوی `TotalPlanState` (منبع حقیقت وضعیت پلن‌ها) جزو همان مجموعه ساخته می‌شود.
3. **ساخت ادمین** — seed ادمین وجود ندارد؛ ادمین با پسورد واقعی اپراتور در زمان درج ساخته می‌شود: بعد از batch، اگر جدول `Account` خالی بود اسکریپت username (پیش‌فرض `admin`) و پسورد مخفی می‌پرسد و `DeployCli create-admin` را صدا می‌زند (`[Type]=Admin` — نردبان Docs/40؛ گاردهای username تکراری و تک‌ادمینی D9 در خود CLI). سپس `verify` همان credential را smoke-check می‌کند. غیرتعاملی: `--admin-user`/`--admin-password` یا env `DEPLOY_ADMIN_USER`/`DEPLOY_ADMIN_PASSWORD`. برای اجراهای بعدی: `Scripts/deploy.sh admin`.
4. اگر هاست به کاربر اجازه‌ی `CREATE DATABASE` نمی‌دهد، دیتابیس را از پنل Plesk بسازید — `Database.sql` با گارد `IF NOT EXISTS` no-op رد می‌شود و بقیه‌ی batch عادی ادامه می‌یابد.

### (د) publish و آپلود FTP (توقف/راه‌اندازی دستی از پنل Plesk)

توقف و راه‌اندازی سایت **دستی توسط اپراتور از پنل Plesk** انجام می‌شود (تصمیم ثبت‌شده — `app_offline.htm` و Plesk API رد شدند؛ اسکریپت‌پذیر نیست).

1. اپراتور سایت را از پنل Plesk **متوقف** می‌کند.

```bash
dotnet publish Backend/Portal -c Release -o Publish/Portal
rm Publish/Portal/appsettings.Development.json
rm Publish/Portal/appsettings.json
rm Publish/Portal/web.config
```

2. ساخت بیلد فرانت

```bash
yarn install
yarn build --output-path ../Publish/wwwroot
```

3. خروجی را فایل‌به‌فایل روی `httpdocs/` آپلود کنید (بدون حذف remote). مسیرهای محافظت‌شده — `data-protection-keys/` (فقط تا پایان این release)، `config/` (legacy OpenVPN داخل درخت publish)، `events-*.log` — هرگز بازنویسی نمی‌شوند (جدول کامل PRESERVE در `Database/LocalDatabase/README.md`) و پوشه‌ی `private/` اصلاً هدف deploy نیست چون بیرون از `httpdocs` است. **کانفیگ سرورها از این release در `<vhost>/config/` است (کنار `private/`، بیرون `httpdocs` — Docs/20 D7/D9)**: این پوشه هدف deploy نیست؛ اپ خودش در اولین start می‌سازدش، ولی ACL باید از پنل به identity اپ داده شود (§۴). اگر app در زیرپوشه‌ی `httpdocs` منتشر شود، کاندید دوم لودر (`../../private/secrets.json`) همان فایل را می‌گیرد. الگوهای `.gitignore` (`**/private/secrets.json` و `appsettings.Production.json`) هم ارسال تصادفی فایل به repo را می‌بندند.

4. اپراتور سایت را از پنل Plesk **راه‌اندازی** می‌کند.

### (هـ) تأیید

- سایت بالا بیاید = گارد سبز = همه‌ی کلیدهای الزامی حاضرند.
- اگر پیام `RequiredSettingsGuard` دیدید، کلیدی جا مانده — نام کلید مقصر و راه‌حل متناسب با environment در خود پیام است.
- برای سرورهای تانل، در `/servers` با «تست اتصال» هر ردیف را پیش از فعال‌سازی سبز کنید؛ گام‌های `tcp` و `forward` همان دو شرط میزبان را برای آن ردیف نشان می‌دهند: خروجی TCP به پورت SSH و bind روی loopback (Docs/25 D12). IIS اپ را با اولین درخواست بالا می‌آورد، پس `events-*.log` فقط بعد از یک بار بازکردن سایت خط‌های شروع را دارد.

## ۴. نکات عملیاتی اولین انتشار

- **بکاپ `data-protection-keys` — فقط تا پایان این release (Docs/20 D11)**: پوشه‌ی کلیدهای Data Protection (Docs/14 M12) فقط برای migration یک‌باره‌ی ستون `Server.Config` به فایل‌ها لازم است؛ در اولین start این release sweep (`LegacyServerConfigMigration`) هر ردیف دارای ستون را decode می‌کند، در `<vhost>/config/<id>.config` و `<id>.key` می‌نویسد و ستون را NULL می‌کند. گم‌شدن پوشه قبل از این start = ردیف‌های رمزشده ناخوانا (با `Log.Warning` نگه می‌مانند و باید دستی دوباره وارد شوند). بعد از migration کامل پوشه مرده است و release بعد حذفش می‌کند.
- **پوشه‌ی `<vhost>/config/` (کانفیگ سرورها — Docs/20 D7/D9)**: plaintext، بیرون `httpdocs`. اپ در اولین start آن را می‌سازد و اگر پوشه داخل درخت سرو‌شده باشد (content root یا `wwwroot`) بالا نمی‌آید. از پنل Plesk به identity اپ روی این پوشه **Modify** بدهید (مثل `private/`)؛ در بکاپ vhost باشد — این فایل‌ها با DB هم‌ارز ارزشمندند (ورود دوباره‌ی کانفیگ همه‌ی سرورها = کار دستی). فایل‌های `.key` روی Linux با مُد `600` نوشته می‌شوند. اگر layout وِهاست چیز دیگری است: `ServerConfigOptions:Path` در `private/secrets.json` (نسبی = نسبت به content root)؛ Development بدون `private/` است و مقدار در `Backend/Portal/appsettings.Development.json` (`../.server-config`، gitignored) می‌آید.
- **دیپلوی فرانت بلافاصله بعد از بک‌اند**: bundle قدیمی `privateKey` را داخل کانفیگ می‌فرستد و بک‌اند جدید آن را 400 می‌کند (Docs/20 D5). از release ایده ۱: bundle قدیمی پس از تمدید ادمین از طرف کاربر صفحهٔ پرداخت را **بدون `target`** باز می‌کند و «فاکتور پیدا نشد» می‌گیرد — فاکتور حالا روی کاربر هدف است (Docs/29).
- **چک‌های پیش از deploy — release ایده ۱ (گروه قیمت)**:
  1. **توزیع `CalculationMethod`**: `SELECT CalculationMethod, COUNT(*) FROM PanelUser GROUP BY CalculationMethod` — اگر مقداری جز NULL/پیش‌فرض است، آن کاربران با این release به گروه `website` و فرمول ترافیکی منتقل می‌شوند (Docs/28 D6). اگر باید قیمت دیگری بمانند، پیش از deploy گروه + پلنشان را بسازید و بعد از start با `/users → گروه` جابه‌جا کنید؛ ستون با `PanelUser.sql` drop می‌شود و این اطلاعات از بین می‌رود.
  2. **آستانهٔ قدیمی**: اگر `ManagementOptions:WalletDeactivationThreshold` در `private/secrets.json` مقدار داشت، همان را روی گروه `website` در `/groups` بگذارید؛ بدون آن تور ساعتی خاموش و کف خرید صفر می‌ماند (بدون مقدار، رفتار قبلی «خاموش» حفظ می‌شود). کلید باقی‌مانده در لاگ boot یک هشدار می‌گیرد.
  3. **پشتیبان `Price`**: ستون‌های `IsDefault`/`CalculatorCode` drop می‌شوند و `State` بازشماره می‌شود (`Visible=2 → Active=1`؛ `Active-but-hidden=1 → Inactive=0`، صفحهٔ اول تغییر نمی‌کند). اگر اسکریپتی مستقیم روی دیتابیس ویرایش شده، پیش از deploy خروجی بگیرید (نسخهٔ seed در تاریخچهٔ git هست).
  4. **فاکتورهای Pending** پیش از deploy نقل‌قول ندارند و از توکن‌های قدیمی `u/d/g` در `Action` تسویه می‌شوند — کاری لازم نیست.
  5. DB توسعه‌ای که پیش‌تر این شاخه را یک‌بار اجرا کرده (ستون `IsDefault` drop شده ولی `State = 2` مانده): دو `UPDATE` بلوک `Price.sql` را یک‌بار دستی بزنید؛ guard عمداً فقط با ستون legacy اجرا می‌شود.
  6. پس از start: لاگ boot برای `Pricing plan … its calculator is unusable` و هشدار `RetiredKeyWarnings` را ببینید؛ `/renewals` و `/groups` را یک‌بار باز کنید.
- **چک پیش از deploy — release استاندارد پول (Docs/35)**: واحد ذخیره با این release تومان واقعی می‌شود (بدون مهاجرت داده — فرض: جداول مالی خالی). روی DB موجود پیش از publish بررسی کنید:
  1. `SELECT COUNT(*) FROM Wallet`، `SELECT COUNT(*) FROM Invoice`، `SELECT COUNT(*) FROM History WHERE Price IS NOT NULL`، `SELECT COUNT(*) FROM UserGroup WHERE Threshold IS NOT NULL` — هرچه جز صفر بود، همان مقادیر باید **پیش از انتشار** ×1000 شوند (تومان)؛ در غیر این صورت موجودی/فاکتورها ۱۰۰۰ برابر کوچک خوانده می‌شوند.
  2. اگر اسکریپت سفارشی در `PricingPlan.CalculatorCode` دارید، فرمول قیمتش را ×1000 و re-save کنید — refresh گارد‌دار فقط اسکریپت وب‌سایتِ با متن فرمول قدیمی را جایگزین می‌کند (seed وب‌سایت در همین release حذف شده؛ پلن از `/plans` دستی ساخته می‌شود).
  3. پس از start: یک افزایش موجودی کوچک بزنید و تطابق عدد مودال، فاکتور و ایمیل را ببینید؛ در `/users` ستون موجودی باید «هزار تومان» باشد.
- **چک پیش از deploy — release پهنای‌باند ترکیبی (Docs/37)**: بک‌اند جدید + اجرای دو فایل seed سیمرغ (`panel-data/pricing-plan-*.sql`، repo جدا) + restart در **یک پنجرهٔ نگهداری** — اسکریپت قدیمی روی بک‌اند جدید و اسکریپت جدید روی بک‌اند قدیم هر دو compile-error (CS9035) هستند. زنجیرهٔ refresh وب‌سایت (hezar → Toman → burst) در همان اجرای batch DB کامل می‌شود (هر DB یک‌بار). پس از restart: لاگ boot برای پلن خراب (`PlanCalculatorWarmup`) و تستر `/plans` روی پلن‌ها (quote: ماهانه 4/8، بقیه null) را ببینید.
- **ادمین**: seed پیش‌فرض حذف شده است؛ ادمین در گام (ج) با پسورد واقعی اپراتور ساخته و verify می‌شود (`Scripts/deploy.sh db`/`admin` → `DeployCli`) — پسورد پیش‌فرضی برای تعویض پس از نصب وجود ندارد.
- **خطای گارد در لاگ‌های هاست** چیزی مخفی نمی‌کند؛ پیام فقط کلیدها و مسیرها را می‌گوید، نه مقادیر.
- **poller تلگرام با کانال فعال**: همان پیش‌نیاز چرخه‌حیات Quartz `JobInterval` را دارد (recycle مدام = offset از دست می‌رود ولی دوباره-delivery بی‌ضرر است — کدها تک‌مصرف‌اند)؛ حلقه‌ی ~۲۵ ثانیه‌ای `getUpdates` خودش درخواست‌های درحال‌انجام نگه می‌دارد و keep-alive است. خطای 409 در لاگ یعنی یک poller دوم (هاست/نسخه‌ی همزمان دیگر) دارد poll می‌کند.
- Admin host فعلاً skeleton است؛ لودر/گارد برایش وصل شده تا در آینده بدون تغییر مکانیزم آماده باشد (Docs/12).
- **طول عمر worker (idle timeout/recycle اپ‌پول؛ Docs/25 §۴.۱۰ و D12):** jobهای پس‌زمینه فقط تا وقتی worker زنده است اجرا می‌شوند. بعد از یک ساعت بی‌کاری، `events-*.log` را برای `Application is shutting down...` و `Application started` بشمارید: جفت‌شدن این دو در بی‌کاری یعنی recycle، و jobها به ping خارجی روی یک endpoint سبک با بازه‌ای کمتر از idle timeout نیاز دارند. بررسی‌های خودکار میزبان (`host-check`) در ۲۰۲۶-۱۱-۲۹ — پس از پاسخ گرفتن روی هاست — از کد حذف شدند؛ کلیدهای `ServerBridgeOptions:HostCheckTargets`/`HostCheckHeartbeatMinutes` اگر در `private/secrets.json` مانده‌اند نادیده گرفته می‌شوند و قابل حذف‌اند.

## ۵. خارج از دامنه

- چرخش/ابطال مقادیر تستی فعلی (تأیید شد تستی‌اند؛ سیستم هنوز منتشر نشده).
- Azure Key Vault / HashiCorp Vault، CI/CD، Plesk Git deploy — تصمیم‌های آینده.
