# Database/LocalDatabase — install set + guarded data migrations

> **English summary**: SQL set for the `FastBypass` MSSQL database, re-applied as one idempotent batch on every release (`Scripts/deploy.sh db` enforces the order below and refuses unlisted `.sql` files). Tables use `CREATE IF NULL` and later-added columns are folded into their `CREATE TABLE`; since the pricing-group release (Docs/28) a change to an **existing** database is a one-time guarded block inside its script (`COL_LENGTH` / `sys.*` checks) — `Price.State`, dropped legacy columns, `PanelUser.GroupId`; the full table is in Docs/09 «مهاجرت داده» and the pre-deploy checks in Docs/19 §4. **There is no admin seed**: the first-release admin is created at deploy time by `DeployCli`. The test databases (`FastBypass_*`) are built from this same folder by `Backend/Tests/Initializer/LocalDatabaseInitializer.cs`.

> **فارسی**: مجموعه‌ی دیتابیس `FastBypass`. هر release همان batch دوباره اجرا می‌شود؛ جدول‌ها با `CREATE IF NULL` و ستون‌های بعدی داخل `CREATE TABLE` ادغام شده‌اند. از release ایده ۱ هر تغییر روی دیتابیس موجود یک بلوک guard یک‌باره در خود اسکریپت است (فهرست: Docs/09 «مهاجرت داده»؛ چک‌های پیش از deploy: Docs/19 §۴). **seed ادمین وجود ندارد**؛ ادمین اول با DeployCli در زمان دیپلوی ساخته می‌شود.

## Run order (manifest)

ترتیب دقیق در آرایه‌ی `MANIFEST` داخل `Scripts/deploy.sh` نگهداری می‌شود:

| # | File | Creates | Notes |
|---|---|---|---|
| 1 | `Database.sql` | database `FastBypass` | بدون `USE` — در بافت master اجرا می‌شود |
| 2 | `Realm.sql` | `Realm` | |
| 3 | `Price.sql` | `Price` | کاتالوگ عمومی صفحه‌ی اول. **مهاجرت داده‌ی یک‌باره** روی DB موجود: `State` ۲→۱ و ۱→۰ (guard: ستون legacy `IsDefault` هنوز هست و `State = 2` وجود دارد)، default constraint به ۱؛ سپس drop ستون‌های legacy (`IsDefault`، `CalculatorCode`) |
| 3b | `UserGroup.sql` | `UserGroup` | گروه قیمت و آستانه (Docs/28)؛ seed گروه `website`. از Docs/56 D4: آستانه `NOT NULL DEFAULT 0` (backfill تهی→صفر، تعویض CHECK) — «null = جارو خاموش» منسوخ است |
| 3c | `PricingPlan.sql` | `PricingPlan`, `PricingPlanRealm` | پلن خرید (Docs/29)؛ `CalculatorCode NVARCHAR(MAX)` = اسکریپت C# قرارداد `IPlanCalculator`؛ `CK_PricingPlan_AxisRanges` (روز ≤ ۳۲۷۶۷، پهنای باند ≤ ۲۵۵)؛ seed پلن `website` (mirrorِ `WebsitePlanCalculator.Source`؛ متن داخل literal نباید `'` داشته باشد؛ سقف اتصال ۸). بلوک‌های guard برای DB ساخته‌شده از پیش‌نویس اولیه‌ی این جدول |
| 4 | `PanelUser.sql` | `PanelUser` | سابق `Account.sql` (Docs/22 D1)؛ بدون seed؛ `Role`/`UserType`/`TelegramChatId`/`GroupId` ادغام‌شده؛ ستون legacy `CalculationMethod` (+ FK به `Price`) با guard drop می‌شود. از Docs/56 D5: `PersonalThreshold` (nullable، `<= 0`) |
| 5 | `Server.sql` | `Server` | `Config VARCHAR(4000)` — **legacy carrier** (Docs/20 D7/D10): از ۲۰۲۶-۱۲ کانفیگ سرورها فایل‌های `<vhost>/config/<id>.config` + `<id>.key` هستند؛ sweep یک‌باره‌ی startup این ستون را migrate و NULL می‌کند و بعد از آن هیچ کدی در آن نمی‌نویسد. ستون فقط تا release بعد می‌ماند (حذفش کار release بعد است) |
| 6 | `VpnAccount.sql` | `VpnAccount` | اکانت VPN (Docs/22 D1) |
| 7 | `Wallet.sql` | `Wallet` | |
| 8 | `History.sql` | `History` | |
| 9 | `ResetPassword.sql` | `ResetPassword` | |
| 10 | `TelegramLink.sql` | `TelegramLink` | Docs/21 D2 |
| 11 | `TrafficData.sql` | `TrafficData` | دلتا-ردیف؛ UK inline روی `SessionId` |
| 12 | `Renewal.sql` | `Renewal` | ستون‌های x-ui (Docs/17 D6/D14) ادغام‌شده؛ از Docs/50: `State` (صف ترتیبی + backfill کوهورت D11)، `StartAt` و `ActivationDeadlineDays` (گذارها، D8)، `AppliedAt` و `UsageAtStart` (قاعده‌ی push و offset مصرف، فاز ۷ — ۲۰۲۶-۱۲-۲۶) |
| 12b | `AccountEntitlement.sql` | `AccountEntitlement` | Docs/50 فاز ۴ — read model ماده‌شده‌ی خط زمانی ترتیبی (سایه؛ FK به VpnAccount) |
| 12c | `DataPlaneBinding.sql` | `DataPlaneBinding` | Docs/50 فاز ۶ — لنگر شمارنده‌ی x-ui (کپی D11 از آخرین Renewal؛ FK/UNIQUE به VpnAccount) |
| 12d | `Outbox.sql` | `Outbox` | Docs/56 — outbox تراکنشی کارِ اعمال سرور (کلید یکتای کار `(Kind, SourceId, DestinationId)`؛ بدون FK — kind معنا را تعیین می‌کند) |
| 12e | `OutboxAttempt.sql` | `OutboxAttempt` | Docs/56 — حسابرسی هر تلاش (FK/CASCADE به Outbox؛ تاریخچه در همه‌ی runها می‌ماند) |
| 13 | `Invoice.sql` | `Invoice` | سابق `PaymentP2.sql`؛ از Docs/56: `PurchaseOutcome` و `ReceiptAmount` (CHECK تساوی با Payable) + بلوک مرزی D2 (باقیمانده‌ی `Verifying` به `Completed`، stamp `Delivered` فقط روی همان باقیمانده) |
| 14 | `InvoiceSequence.sql` | sequence | start ثابت ۱۰۰۰۱؛ بدون وابستگی به Wallet |
| 15 | `Indexes.sql` | indexes | مسیرهای داغ (Docs/14 H20) |
| 16 | `TotalPlanState.sql` | view | منبع حقیقت وضعیت پلن‌ها |
| 17 | `PlanState.sql` | view | |

گارد manifest در `deploy.sh` هر فایل `.sql` جدید این پوشه را که در لیست نیست abort می‌کند — فایل جدید را حتماً به `MANIFEST` اضافه کنید تا از release بعدی جا نماند.

## Usage

```bash
# کل batch + ساخت ادمین در اولین اجرا (پرامپت تعاملی)
Scripts/deploy.sh db --secrets /path/to/private/secrets.json

# با پارامترهای صریح
Scripts/deploy.sh db -S <host> -U <login> -P '<password>'

# دیتابیس با نام دلخواه (توکن FastBypass در USE/CREATE بازنویسی می‌شود — همان
# جایگزینی global که هاست تست با ReplaceDatabaseName انجام می‌دهد) + رد شدن از
# Database.sql وقتی دیتابیس از قبل ساخته شده (مثلاً از پنل هاستینگ):
Scripts/deploy.sh db -S <host> -U <login> -P '<password>' --database MyPanel --no-create-db

# فقط ساخت/تأیید ادمین (اجراهای بعدی)
Scripts/deploy.sh admin --secrets /path/to/private/secrets.json
```

- `--secrets`: کپی محلی `private/secrets.json`؛ کلید `LocalDatabaseOptions:ConnectionString` خوانده می‌شود و اولویت دارد. فایل هرگز echo/لاگ نمی‌شود.
- رمزها فقط از env (`SQLCMDPASSWORD`، `DEPLOY_ADMIN_PASSWORD`) عبور می‌کنند، نه command line.
- لاگ کامل: `Scripts/logs/deploy-<timestamp>.log` (gitignore).

## Idempotent model

هر release **همان batch** را دوباره اجرا می‌کند: همه‌ی اسکریپت‌ها با `IF OBJECT_ID ... IS NULL` / `IF NOT EXISTS` گارد شده‌اند و اجرای دوباره no-op است. ستون‌های جدید داخل همین `CREATE TABLE` ها ادغام می‌شوند (نه اسکریپت delta)، ولی از release ایده ۱ **تغییر معنای داده‌ی موجود** یک بلوک guard یک‌باره در همان فایل است و باید با نشانه‌ای قابل‌اتکا گارد شود (`COL_LENGTH` ستون legacy، `sys.*`، یا مقداری که مدل جدید دیگر نمی‌نویسد) — نه با `IF NOT EXISTS` روی چیزی که بعد از اجرا هم صادق می‌ماند. چک‌های پیش از deploy این release: [Docs/19 §۴](../../Docs/19-deploy-runbook.md).

## Admin account

- در این پوشه **هیچ seed ادمینی نیست** (تصمیم M29-adjacent، Docs/19): ادمین اول با پسورد واقعی اپراتور و `Role=Admin` + `AllowSelfService` در زمان درج ساخته می‌شود — `Backend/Tools/DeployCli` (`create-admin` / `verify`).
- DeployCli از درج ادمین دوم (Docs/20 D9: تک‌ادمین) و از بازنویسی username تکراری خودداری می‌کند.
- ادمین فقط در تست سناریو به‌صورت seed وجود دارد: `Backend/Tests/Data/Sql/DbScenario/init.sql` (username/password تستی `admin`/`admin`).

## Preserved paths (for the future publish/ftp stage)

| مسیر | مالک | قاعده |
|---|---|---|
| `private/` (کنار `httpdocs/`) | اپراتور | secretهای M29؛ **هرگز** هدف آپلود/حذف نیست |
| `data-protection-keys/**` | اپ (M12) | **فقط تا پایان این release (Docs/20 D11)**: کلیدهای decode‌کردن ستون legacy `Server.Config` در sweep اولین start؛ بعد از migration مرده است. تا آن start در بکاپ بماند |
| `events-*.log` | اپ (Serilog) | لاگ رولینگ |
| `config/**` (داخل درخت publish) | اپراتور | legacy OpenVPN: `default.ovpn` / کلید خصوصی — هیچ کدی نمی‌خواندش |
| **`<vhost>/config/**`** (کنار `private/`، بیرون `httpdocs` — Docs/20 D7/D9) | اپ (ACL از اپراتور) | کانفیگ سرورها: `<id>.config` (JSON camelCase، بدون کلید) و `<id>.key` (کلید خصوصی OpenSSH، مُد ۶۰۰). plaintext؛ در بکاپ باشد؛ `ServerConfigOptions:Path` برای layout دیگر |
| `appsettings.json` | deploy-managed | بازنویسی مجاز (مقادیر تستی؛ override پروداکشن از `private/secrets.json`) |

گردش‌کار آینده: توقف/راه‌اندازی سایت **دستی از پنل Plesk**؛ آپلود فایل‌به‌فایل با skip-list بالا؛ بدون حذف remote.

## Warnings

- `../DropAll.sql` (پوشه‌ی والد `Database/`) **فقط dev** است — هرگز روی پروداکشن اجرا نشود (همه‌ی آبجکت‌ها را می‌اندازد).
- تست‌ها از همین پوشه دیتابیس سناریو می‌سازند (`StructureFilesPath` در `appsettings.json`) — تغییر این فایل‌ها رفتار تست را تغییر می‌دهد.
- ران‌بوک کامل انتشار: [Docs/19-deploy-runbook.md](../../Docs/19-deploy-runbook.md).
