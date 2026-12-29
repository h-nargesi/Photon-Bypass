# Docs/09-database.md — Database

> **English summary**: Two databases. Local MSSQL (`FastBypass`, scenario `FastBypass_DbScenario`) holds accounts, wallet, history, renewals, traffic, servers, realms, prices — its heart is the `TotalPlanState` view that computes current plan state from cumulative traffic windows. The Radius MySQL DB (RadiusDesk) is read via `RadDbContext`. Schema scripts live in `Database/LocalDatabase/`; test seed data in `Backend/Tests/Data/`. Sensitive values are referenced by config key only.

## Local DB (دیتابیس محلی MSSQL)

- دیتابیس: `FastBypass` (تولید) و `FastBypass_DbScenario` (سناریو/تست). connection string در `LocalDatabaseOptions:ConnectionString` (`Backend/Portal/appsettings.json`) — **مقدار در مستندات تکرار نمی‌شود**.
- اسکریپت‌ها در `Database/LocalDatabase/`؛ اجرا به‌ترتیب: ابتدا `Database.sql` سپس بقیه‌ی `.sql` (FK ها ترتیب را تعیین می‌کنند؛ initializer تست پوشه را topological مرتب می‌کند).
- مجموعه **فقط نصب تازه** است: چون هنوز release‌ای منتشر نشده، اسکریپت migration/ALTER حذف و همه‌ی ستون‌های بعداًاضافه‌شده داخل `CREATE TABLE` مربوطه ادغام شده‌اند.

### Tables (جداول)

| File | Table | Key / Unique | Notes |
|---|---|---|---|
| `Database.sql` | (db creation) | — | ساخت دیتابیس `FastBypass`. |
| `PanelUser.sql` | `PanelUser` | `PK Id`, `UK_PanelUser_Username`, `UK_PanelUser_Email` (filtered), `UK_PanelUser_Mobile` (filtered), `UK_PanelUser_TelegramChatId` (filtered), `FK_Owner→PanelUser`, `FK GroupId→UserGroup`, `CK_PanelUser_PersonalThreshold` | نیمه‌ی پنل از تفکیک `Account` (Docs/22 D1): لاگین/تماس/نقش‌ها (`Role`، `UserType`) و `Status TINYINT DEFAULT 0` (فقط 0/2 — Docs/22 D12). `GroupId` گروه قیمت است (Docs/28؛ فقط ادمین NULL). `PersonalThreshold INT NULL` (Docs/56 D5) override شخصی آستانه است — NULL یعنی میراث آستانه‌ی گروه؛ ستون تا Phase 2 فقط ذخیره است. `AccountPrefix` (Docs/42) ریشه‌ی فضای نام یوزرنیم‌ها. ستون legacy `CalculationMethod` (FK به `Price`) با guard drop می‌شود — دیگر خواننده‌ای ندارد. **بدون seed ادمین** — ادمین در زمان دیپلوی ساخته می‌شود (بخش Security note زیر). |
| `VpnAccount.sql` | `VpnAccount` | `PK Id`, `FK UserId→PanelUser` (CASCADE), `FK RealmId→Realm` NOT NULL, `UK_VpnAccount_Username` (≤32) | نیمه‌ی VPN: هویت per-account، realm پین‌شده (Docs/22 D5)، قاعده‌ی یوزرنیم D3، `VpnPassword`، `Status` (0/1/2)، مهرهای هشدار/چرخش UUID. |
| `Wallet.sql` | `Wallet` | `PK Id`, `FK UserId→PanelUser`, `FK ActorId→PanelUser` | کیف پول + `InvoiceCode`. موجودی = `sum(Amount*Direction)` روی ردیف‌های شمرده‌شده: `Completed` و `Rejected` همیشه، `Verifying` فقط تا وقتی کاربر خریدِ `Rejected` ندارد (Docs/15 فاز بررسی، note 4). `Rejected=5` فقط روی دبیتِ خرید. `ActorId` (Docs/20 D5/فاز ۳) ادمینِ issuer تراکنش دستی است؛ روی ردیف‌های سیستمی NULL. |
| `History.sql` | `History` | `PK Id` | لاگ رویداد روی `Target`. |
| `ResetPassword.sql` | `ResetPassword` | — | توکن بازنشانی. |
| `Renewal.sql` | `Renewal` | `PK Id`, `FK VpnAccountId→VpnAccount` (CASCADE), `WalletDebit/WalletCredit` | One purchase = one **grant** of the sequential timeline (Docs/50 D1): `State TINYINT NULL` — NULL = the legacy cohort (the last NULL row of an account is its head with the stacked merged limits, earlier ones are consumed), `Queued`/`Active`/`Consumed`/`Expired`/`Revoked` mark sequential rows, queue order = `Id` per account. The x-ui usage truth stays here: `TrafficUsed`, `LastActiveTime`, and the merged-lookahead **projection** `ExpirationDate`/`CumulativeTrafficLeft` (the tail — the head's remaining plus the queued quotas; written on the newest row by the settlement, retired by the phase-7 reconciler). Docs/50 D8 (phase 7): `StartAt` — the start the transition service observed when a queued grant reached the head (NULL = never needed one; the timeline takes it over its prediction), and `ActivationDeadlineDays` — the first-auth deadline days snapshotted at settlement, so a queued first-auth grant's deadline can be counted from the actual head-open moment (NULL for ordinary grants). The transition service writes these columns only, through `StampGrants` (column-scoped, deadline only while `ActivationDate IS NULL`). `LastSeenCounter`/`LastPollTime` are **one-release leftovers**: the counter anchor moved to `DataPlaneBinding` (Docs/50 phase 6) and they are read only as the transitional fallback until the anchor copy has run. Bandwidth (Docs/37 D1): `RateLimitInMeg`/`RateLimitBurstInMeg` (TINYINT NULL; NULL = unlimited / no burst). First-auth lifecycle (Docs/39): `FirstAuth`, `ActivationDate`. |
| `AccountEntitlement.sql` | `AccountEntitlement` | `PK Id` (= `VpnAccount.Id`, not an identity), `FK Id→VpnAccount` (CASCADE) | Docs/50 §3, phase 4: the materialized read model of the sequential timeline — exactly one row per account. `CurrentGrantId` (NULL = no usable grant), `EffectiveExpiry`/`EffectiveTrafficLeft` (the current grant; NULL = unlimited axis), `Connections`, `Bandwidth`, the queue summary (`QueuedCount`/`QueuedDays`/`QueuedTrafficBytes`), the tail (`TailEndAt`/`TailTrafficLeft`), `Version` (increments on every change — the versioned idempotent apply of the phase-7 reconciler). Written by the hourly materializer (`AccountEntitlementService`, in `JobInterval`); per-request readers evaluate the timeline fresh instead (`IAccountEntitlementService.EvaluateAccount`). The repository's `Save` is an upsert (the id is never an identity). |
| `DataPlaneBinding.sql` | `DataPlaneBinding` | `PK Id` (identity), `UQ_DataPlaneBinding_AccountId` (one row per account), `FK AccountId→VpnAccount` (CASCADE) | Docs/50 §3, phase 6: the x-ui counter anchor of an account — `CounterAnchor BIGINT NULL` (the cumulative counter's epoch, Docs/17 D6 as amended; NULL = the first poll charges everything) and `LastPollAt` (the on-demand freshness signal, Docs/43 D6 as amended), plus `ServerId`. A counter belongs to a client on one server, never to a purchase. The script's second batch is the **D11 anchor phase**: it copies each account's latest renewal anchor into a binding row, guarded by `NOT EXISTS` (idempotent; accounts without an anchor get no row). The phase-7 reconciler adds `ExternalId`/`AppliedVersion` with its own guarded block. |
| `Outbox.sql` | `Outbox` | `PK Id` (identity), `UK_Outbox_WorkKey (Kind, SourceId, DestinationId)`, `IX (Status, NextDueAt)` — **no FKs** (the kind decides what the ids mean) | Docs/56 D6: the transactional outbox of server application work — one logical item per work key (today `Kind = GrantApplication`: source = `Renewal.Id`, destination = `VpnAccount.Id`). `Status TINYINT` (0=Pending, 1=Running, 2=Applied, 3=Failed, 4=Closed), `Run`/`Attempts` (the three-attempt schedule per run), `NextDueAt` (retry time while Pending, claim lease while Running), `AppliedAt`, `Reason` (terminal failure or close reason). Only `IOutboxRepository` writes it. |
| `OutboxAttempt.sql` | `OutboxAttempt` | `PK Id` (identity), `FK OutboxId→Outbox` (CASCADE), `IX (OutboxId)` | Docs/56 D6: the per-attempt audit — one row per attempt outcome (`Run`, `Attempt`, `Outcome` 0=Succeeded/1=Failed/2=Uncertain, `Reason`, `At`), kept across runs (reactivation starts `Run + 1`; the history stays). |
| `Invoice.sql` | `Invoice` | `PK Code` (از `InvoiceSequence`، بدون identity), `FK UserId→PanelUser`, `FK VpnAccountId→VpnAccount` (nullable، Docs/22 D8), `IX (UserId, Status)`, `CK` XOR رسید, `CK_Invoice_ReceiptAmount` | والد فاکتور: `Kind (1=TopUp,2=Plan)`, `Title`, `TotalPrice`, `WalletDeduction`, `Payable`, `Action nvarchar(400)`, `Status` (enum مستقل `InvoiceStatus` از Docs/56 D1 — مقادیر عددی همان دوره‌ی مشترک با `BalanceStatus`، بعلاوه‌ی `Delivered=6`؛ ۵ برای `Rejected` رزرو می‌ماند), `PurchaseOutcome TINYINT NULL` (Docs/56 D2 — نتیجه‌ی خرید، مستقل از وضعیت پرداخت), `ReceiptAmount INT NULL` (Docs/56 D3 — تومان، وقتی ست شود باید `= Payable` باشد), `ReceiptImage/ReceiptText/ReceiptAt`. **نقل‌قول خرید** (Docs/29، بدون FK تا حذف پلن فاکتور را قفل نکند): `PlanId`, `QuoteUsers`, `QuoteDays`, `QuoteTraffic`, `QuoteBandwidth` (NULL = نامحدود), `QuoteBandwidthBurst` (INT NULL، Docs/37 — NULL = بی-burst، هم‌نوع `QuoteBandwidth`), `ActorId`. |
| `PlanState.sql` | `PlanState` | — | **view** mapping (نه جدول پر-شده؛ فیلتر `TotalPlanState` روی آخرین تمدید — `ISNULL(RowNumber, 1) = 1` → یک ردیف به‌ازای هر `VpnAccount`)؛ منبع مستقیم `PlanStateEntity`. `RenewalId` (NULL = بدون تمدید) تنها نشانگر «پلن دارد» است: هر ستون پلن از Docs/29 nullable است و NULL یعنی نامحدود. |
| `TrafficData.sql` | `TrafficData` | `PK Id`, `UK (NasId, SessionId)` inline | رکورد ترافیک دوره‌ای؛ `SessionId VARCHAR(64)` برای کلیدهای مصنوعی روزانه‌ی x-ui (Docs/17 D7). |
| `Server.sql` | `Server` | `PK Id`, `FK RealmId→Realm` | سرور با `Features` (Flags) و `OsType`؛ `CapacityBytes BIGINT` = ترافیک ۳۰روزه‌ی قابل‌فروش **به بایت** (Docs/24 D1؛ ظرفیت realm = جمع آن روی NASهای فعال)؛ `Config VARCHAR(4000)` — **legacy carrier** (Docs/20 §۸ D7/D10/D11): کانفیگ سرورها فایل‌های `<vhost>/config/<id>.config` + `<id>.key` هستند (بیرون از DB، ACL اپراتور)؛ sweep یک‌باره‌ی startup این ستون را migrate و NULL می‌کند؛ فقط تا release بعد می‌ماند. |
| `Realm.sql` | `Realm` | `PK Id` | گروه سرور: `Name NVARCHAR(15)` (شناسه‌ی سیستمی) + `Title NVARCHAR(50) NULL` (متن نمایشی به مشتری، خالی = fallback به `Name` — Docs/24 D5) + `CapacityOverrideBytes` (بازنویسی ظرفیت دستی، T3). |
| `Price.sql` | `Price` | `PK Id` | کاتالوگ عمومی صفحه‌ی اول: `State` 0 = Inactive، 1 = Active (فقط Active نمایش داده می‌شود). **مهاجرت داده‌ی یک‌باره** (بخش «مهاجرت داده» زیر): مدل قدیم 0/1/2 بود و فقط 2 نمایش داده می‌شد → `2→1`، `1→0`، و default constraint به ۱. ستون‌های legacy (`IsDefault`، `CalculatorCode`) در صورت وجود drop می‌شوند. |
| `PricingPlan.sql` | `PricingPlan`, `PricingPlanRealm` | `PK Id`, `FK GroupId→UserGroup`, `UQ (GroupId, Name)`, `CK` محورها (Base ≤ Ceiling، مضرب Base، جفت کامل، حداقل یک محور), `CK_PricingPlan_AxisRanges` | پلن خرید (Docs/29): جفت‌های Base/Ceiling روز/ترافیک/اتصال/پهنای‌باند و `CalculatorCode NVARCHAR(MAX)` — متن یونیکدِ اسکریپت C# قرارداد `IPlanCalculator`؛ `AxisRanges` سقف روز ≤ ۳۲۷۶۷ و پهنای باند ≤ ۲۵۵ (نوع ستون‌های `Renewal`). seed پلن `website` حذف شده (0cdfb4d — پلن دستی ساخته می‌شود، Docs/35 D6)؛ تنها نسخهٔ SQL اسکریپت، بلاک refresh گاردشده است: گارد به «هر متن پیش از burst» گسترش یافت (hezar→Toman→burst در یک batch، یک‌باره، اسکریپت ویرایش‌شدهٔ اپراتور دست‌نخورده — Docs/37 §۵). |
| `InvoiceSequence.sql` | (sequence) | — | کد فاکتور اتمیک؛ شروع ثابت 10001 روی نصب تازه (Docs/14 C4). |
| `TotalPlanState.sql` | `TotalPlanState` (VIEW) | — | محاسباتی per-renewal (یک ردیف به‌ازای هر تمدید) — پایه‌ی ویوی `PlanState`. |
| `Indexes.sql` | (indexes) | — | ایندکس‌های مسیر داغ (Docs/14 H20) روی TrafficData/Renewal/History/Wallet/PanelUser/VpnAccount؛ `IX_TrafficData_VpnAccountId_Id` برای پنجره‌ی تجمعی ویوی `TotalPlanState` (Docs/14 M51)؛ `IX_Wallet_UserId_Status INCLUDE (Amount, Direction)` برای aggregate موجودیِ قاعده‌ی ردیف‌های شمرده‌شده (Docs/15 note 4 — idempotent، روی دیتابیس منتشرشده هم قابل اجرا). |

> ایندکس‌های یکتای فیلترشده: `UK_Account_Email` و `UK_Account_Mobile` فقط روی ردیف‌های NOT NULL اعمال می‌شوند تا چند کاربر با ایمیل/موبایل خالی مجاز باشند (`Account.sql`؛ پنجره‌ی TOCTOU ثبت‌نام را می‌بندد — Docs/14 L11).

> **Seed سرور با SQL دستی — بزرگی/کوچکی حروفِ کلیدهای JSON در `Config`**: `ServerEntity.Config` با `System.Text.Json` پیش‌فرض deserialize می‌شود و **case-sensitive** است؛ کلیدها باید PascalCase باشند: `SshConfig`، `WebApiConfig`، `Ssl`، `HostName`، `BasePath`، `InboundId`. کلید camelCase (مثل `ssl`) **بدون خطا نادیده گرفته می‌شود** و مقدار پیش‌فرض می‌ماند (مثلاً `Ssl=false` → درخواست روی HTTP ساده به پورت API-SSL). camelCase فقط از مسیر ادمین API (`/api/server/create`، binding غیرحساس ASP.NET) کار می‌کند (Docs/24 §3).

> **کلیدهای حالت تانل (Docs/25 §4.1، پیاده‌سازی ۲۰۲۶-۱۱-۲۶)**: `Server.Config` یک کلید جدید `Transport` دارد (`"Direct"` پیش‌فرض، `"SshTunnel"`) که با `JsonStringEnumConverter` **به‌صورت رشته** خوانده و نوشته می‌شود — ردیفی که این کلید را ندارد `Direct` است. `SshConfig` سه کلید جدید گرفته: `PrivateKey` (متن کامل کلید خصوصی OpenSSH)، `PassPhrase`، `HostKeySha256` (پین، `SHA256:<base64 بدون padding>`؛ پیش از ذخیره نرمال می‌شود). این فیلدها داخل همان `Config` محافظت‌شده می‌مانند و هرگز از API خوانده نمی‌شوند؛ در SQL خام راز ننویسید (متن ساده در دیتابیس می‌ماند — Docs/25 §4.12). ستون یا migration تازه‌ای لازم نیست.

### Security note: admin account (بدون seed)

`Account.sql` دیگر **هیچ ادمین پیش‌فرضی seed نمی‌کند**. ادمین اولین انتشار با پسورد واقعی اپراتور و `[Type]=Admin` (نردبان Docs/40) در زمان درج ساخته می‌شود: `Backend/Tools/DeployCli` (`create-admin`/`verify`) که از `Scripts/deploy.sh` صدا زده می‌شود (ران‌بوک: Docs/19 §ج). گاردها: username تکراری بدون بازنویسی رد می‌شود و وجود هر ادمین دیگر، درج ادمین دوم را بلاک می‌کند (Docs/20 D9: تک‌ادمین). تنها fixture ادمین با پسورد تستی، seed داده‌ی سناریوی تست است (`Backend/Tests/Data/Sql/DbScenario/init.sql`) که هرگز روی پروداکشن اجرا نمی‌شود.

## `TotalPlanState` view (نمایش کلیدی)

`Database/LocalDatabase/TotalPlanState.sql` مهم‌ترین artifact SQL است. خروجی آن **یک ردیف به‌ازای هر تمدید** است؛ ویوی `PlanState` (`PlanState.sql` = `TotalPlanState WHERE ISNULL(RowNumber, 1) = 1`) آن را به «وضعیت فعلی پلن» — دقیقاً یک ردیف برای هر اکانت (آخرین تمدید) — کاهش می‌دهد و `PlanStateRepository` همین را می‌خواند و `PlanStateEntity` را پر می‌کند. ستون `va.Status` (که view به `PlanStateEntity.Status` از نوع `VpnAccountStatus` مپ می‌کند) بدون فیلتر عبور داده می‌شود — فیلتر وضعیت فقط در C# اعمال می‌شود تا `GetPlanState(account_id)` برای اکانت غیرفعال هم ردیف برگرداند.

### منطق خط‌به‌خط

```mermaid
flowchart TB
    A[Renewal rows per account] -->|ROW_NUMBER ordered by Id DESC, 1 = latest| R1[RowNumber per renewal]
    R1 -->|SUM TrafficLimit UNBOUNDED PRECEDING..1 PRECEDING| R2[TrafficLimitRangeStart]
    R2 -->|RangeEnd = TrafficLimit + RangeStart| R3[Ranges per renewal]
    T[TrafficData rows per account] -->|SUM DataIn+DataOut preceding| TD[CumulativeTrafficUsed]
    TD -->|MAX StartSession| TD2[LastConnectTime]
    R3 -->|join: RangeStart <= Cum < RangeEnd| JOIN[match each traffic row to its renewal band]
    JOIN -->|ROW_NUMBER order by TotalTrafficUsed DESC| TOP[TopTrafficData per (account,renewal)]
    TOP -->|WHERE TopTrafficData = 1| OUT[one row per renewal]
    OUT -->|PlanState view, ISNULL RowNumber, 1 = 1| CUR[one row per account = current plan]
    A -->|Renewal.ExpirationDate, stored at purchase - D16| EXP[ExpirationDate]
    JOIN -->|TrafficLeft = RangeEnd - TotalTrafficUsed| OUT2[TrafficLeft]
```

توضیح مفهومی:

1. **شماره‌گذاری تمدیدها**: برای هر اکانت، تمدیدها به ترتیب `Id` **نزولی** شماره‌گذاری می‌شوند؛ `RowNumber = 1` = آخرین تمدید (هم‌قرارداد با `RenewalRepository.GetLatestByAccountIds` و `TrafficDataRepository.GetLastNasId`).
2. **`PlanState`**: `TotalPlanState WHERE ISNULL(RowNumber, 1) = 1` → دقیقاً یک ردیف به‌ازای هر `VpnAccount` (آخرین تمدید؛ اکانت بدون تمدید با ستون‌های پلن NULL). ستون `RowNumber` دیگر در خروجی `PlanState` نیست (۱۴۰۵/۰۹/۰۶). `RenewalId` = `Renewal.Id` همان آخرین تمدید و NULL برای اکانت بدون تمدید — `VpnAccountRepository.GetAccountsOverview` از آن `HasPlan` می‌سازد؛ قبل از Docs/29 `SimultaneousUser IS NULL` این نقش را داشت و با nullable شدنش، پلن «اتصال نامحدود» را «بدون پلن» نشان می‌داد.
3. **دامنه‌ی ترافیک هر تمدید**: مجموع ترافیک تمدیدهای قبلی (`TrafficLimitRangeStart` از `SUM() OVER(... ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING)`) تا `RangeStart + TrafficLimit` (`RangeEnd`). یعنی هر تمدید یک «بان» از ترافیک تجمعی به خود اختصاص می‌دهد.
4. **ترافیک تجمعی**: روی `TrafficData`، `DataIn + DataOut` به‌صورت تجمعی محاسبه می‌شود (`CumulativeTrafficUsed`) و `LastConnectTime` با `MAX(StartSession)`.
5. **تطبیق**: هر ردیف ترافیک به تمدیدی وصل می‌شود که `CumulativeTrafficUsed` (مجموعِ ردیف‌های **قبلی** — هر session به بانی که در آن شروع شده ثبت می‌شود) در بازه‌ی `[RangeStart, RangeEnd)` آن قرار باشد.
6. **انتخاب ردیف برتر**: برای هر `(account, renewal)`، ردیف ترافیک با بیشترین `TotalTrafficUsed` برچسب `TopTrafficData=1` می‌گیرد.
7. **فیلتر نهایی**: `WHERE ISNULL(pl.TopTrafficData, 1) = 1` — یعنی یا ردیف برتر است یا اصلاً تطبیقی وجود ندارد (اکانت بدون ترافیک).
8. **باقیمانده‌ها**: `ExpirationDate` = ستون `Renewal.ExpirationDate` (ذخیره‌شده هنگام خرید توسط `PlanApplication` — D16) و `TrafficLeft = RangeEnd - TotalTrafficUsed`.

> **بانِ ترافیک در اکانت چندتمدیدی**: `TrafficLeft/TrafficUsed/LastConnectTime` فقط وقتی non-NULL هستند که مصرف تجمعی در بانِ همان تمدید باشد؛ در اکانت چندتمدیدی NULL به معنی «نامحدود» نیست (Docs/14 M53).

### مهاجرت داده (از release ایده ۱)

هر release کل پوشه را دوباره اجرا می‌کند (`Scripts/deploy.sh db`)، پس هر تغییر روی دیتابیس موجود باید در خود اسکریپت و با guard یک‌باره باشد؛ بلوک `CREATE IF NULL` به‌تنهایی کافی نیست:

| تغییر | کجا | guard |
|---|---|---|
| `PanelUser.GroupId` | `PanelUser.sql` | `COL_LENGTH IS NULL` + ایندکس فیلترشده؛ backfill در `UserGroupBackfill` (startup) |
| `Invoice.PlanId/Quote*/ActorId` | `Invoice.sql` | `COL_LENGTH IS NULL` |
| `Invoice.QuoteBandwidthBurst` / `Renewal.RateLimitBurstInMeg` | `Invoice.sql` / `Renewal.sql` | `COL_LENGTH IS NULL` (Docs/37) |
| `Renewal.SimultaneousUser NULL` | `Renewal.sql` | `is_nullable = 0` |
| `Price.State` ۲→۱ و ۱→۰ + default ۱ | `Price.sql` | ستون legacy `IsDefault` هنوز هست **و** ردیف با `State = 2` هست — شرط دوم به‌تنهایی خطرناک بود (درج دستی ۲ در مدل جدید کل کاتالوژ را غیرفعال می‌کرد) |
| drop `Price.IsDefault/CalculatorCode` | `Price.sql` | `COL_LENGTH` + نام constraint |
| drop `PanelUser.CalculationMethod` | `PanelUser.sql` | `COL_LENGTH`؛ FK با lookup روی جدول هدف (نه نام) |
| `PricingPlan.CalculatorCode NVARCHAR`، `CK_PricingPlan_AxisRanges`، سقف اتصال seed | `PricingPlan.sql` | `sys.columns.system_type_id`، `sys.check_constraints`، `UPDATE … WHERE ConnectionsCeiling = 255` |
| `UserGroup`، `PricingPlan`، seedها | همان فایل‌ها | `OBJECT_ID IS NULL` / `IF NOT EXISTS` |
| `Renewal.State` (sequential grant state) | `Renewal.sql` | `COL_LENGTH IS NULL` (Docs/50 phase 5) — existing rows stay NULL = the legacy cohort, nothing is backfilled |
| `AccountEntitlement`, `DataPlaneBinding` (new tables) | their own scripts | `OBJECT_ID(...) IS NULL` (Docs/50 phases 4 and 6) |
| `Renewal.StartAt`, `Renewal.ActivationDeadlineDays` (observed grant starts; the first-auth deadline days) | `Renewal.sql` | `COL_LENGTH IS NULL` (Docs/50 D8, phase 7) — existing rows stay NULL |
| `Renewal.AppliedAt`, `Renewal.UsageAtStart` (the push marker; the account usage when the grant started) | `Renewal.sql` | `COL_LENGTH IS NULL` (Docs/50 phase 7, 2026-12-26); backfill `AppliedAt IS NULL` → `AppliedAt = Created` for non-terminal rows, `UsageAtStart` for sequential heads only — re-running changes nothing |
| Copy of the x-ui counter anchor into `DataPlaneBinding` | `DataPlaneBinding.sql` | `NOT EXISTS (binding for the account)` and a latest renewal that carries an anchor or a poll time (Docs/50 D11, the anchor phase — re-running copies nothing new) |
| `Invoice.PurchaseOutcome`, `Invoice.ReceiptAmount` + `CK_Invoice_ReceiptAmount` | `Invoice.sql` | `COL_LENGTH IS NULL` / `sys.check_constraints` (Docs/56 D2/D3) — **no backfill**: the historical cohorts keep NULL; the `= Payable` check applies to rows that declare an amount |
| `PanelUser.PersonalThreshold` + `CK_PanelUser_PersonalThreshold` | `PanelUser.sql` | `COL_LENGTH IS NULL` / `sys.check_constraints` (Docs/56 D5) — every row inherits its group floor at the cutover |
| `UserGroup.Threshold NOT NULL DEFAULT 0` + the plain `<= 0` CHECK | `UserGroup.sql` | `UPDATE … WHERE Threshold IS NULL` then `sys.columns.is_nullable = 1` for the alter; the CHECK swap guards on the old definition mentioning `IS NULL` (Docs/56 D4) — production holds zero NULL rows (Docs/55 §1) |
| The Docs/55 D2 boundary block (still-`Verifying` residual → `Completed`; the `Delivered` stamp only on that residual) | `Invoice.sql` | idempotent by state: the `Verifying` predicates find nothing after the first run (Docs/56 §3) — the stamp runs **before** the status flips, which is what keeps the historical 78 approved receipts unstamped |
| `Outbox`, `OutboxAttempt` (new tables) | their own scripts | `OBJECT_ID(...) IS NULL` (Docs/56 D6) |

چک‌های پیش از deploy و موارد عملیاتی (مقدار قدیمی `WalletDeactivationThreshold`، توزیع `CalculationMethod`) در [Docs/19](19-deploy-runbook.md). فاکتورهای `Pending` پیش از این release نقل‌قول ندارند و از توکن‌های `u/d/g` در `Action` تسویه می‌شوند (Docs/29).

## Radius DB (دیتابیس ردیوس MySQL)

- دسترسی از طریق `RadDbContext` (`Backend/RadiusDesk/Repository/DbContext/`) با options `RadDapperOptions` (بلوک سراسری‌اش از appsettings و گارد حذف شد؛ bind نشده و dormant است — فعال‌سازی آینده per-server از `Server.Config.DataBaseInfo`، Docs/16).
- جداول RadiusDesk که استفاده می‌شوند (نام‌ها در repoها): `RadAcct` (حسابداری اتصال)، `permanent_users`، `nas`، `UserPlanState`، `TopUp`، `Profile`، `Realm` (مستقل از realm محلی)، `Cloud`.
- **قاعده‌ی دسترسی** (`analyse.md:308`): **read مستقیم از rad-db**، **write از طریق rad-api** (Web API `cake4/rd_cake` در `RadiusDeskService`) تا بار روی FreeRADIUS کمتر شود.

```mermaid
erDiagram
    PanelUser ||--o{ VpnAccount : owns
    VpnAccount ||--o{ Renewal : has
    PanelUser ||--o{ Wallet : owns
    PanelUser ||--o{ Invoice : billed
    PanelUser ||--o{ History : logged
    VpnAccount ||--o{ TrafficData : recorded
    Renewal ||--|| Wallet : debit_credit
    Invoice ||--o{ Wallet : "credit/debit rows by InvoiceCode"
    Realm ||--o{ Server : contains
    Server }o--|| Process : runs
    Price
    UserGroup ||--o{ PanelUser : GroupId
    UserGroup ||--o{ PricingPlan : contains
    PricingPlan ||--o{ PricingPlanRealm : offered_on
    Renewal }o..|| TotalPlanState : "computed ranges"
    TrafficData }o..|| TotalPlanState : "cumulative match"
```

## Test data (داده‌های تست)

در `Backend/Tests/Data/`:

- `Local/`, `Radius/`, `Sql/`, `Mikrotik/` — فایل‌های `.json`/`.sql` داده‌های seed سناریوی تست (ادمین سناریو `admin`/`admin` در `Sql/DbScenario/init.sql` live می‌کند؛ `Local/account.json` مکانیزم mock جداست).
- `config.ovpn` — نمونه‌ی فایل کانفیگ OpenVpn برای تست‌های گواهی.
- تست‌ها با `ServiceInitializer` (`Backend/Tests/Initializer/ServiceInitializer.cs`) یک host کامل (`AddAppServices` + `AddPortalServices` + `AddAdminServices`) می‌سازند و mockها را با reflection رجیستر می‌کنند.
