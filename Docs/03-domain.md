# Docs/03-domain.md — Domain model & rules

> **English summary**: The `Domain` project holds entities (mapped to MSSQL tables), enums (mostly `[Flags]`), pure-static business helpers (`AccountBusiness`, `RenewalBusiness`, `PlanStateBusiness`, `WalletBusiness`), and stable repository/service interfaces. It references nothing outward. This file is the reference for entity↔table, enum values, and the exact business rules (time multiples of 30, deactivation thresholds 7/40 days; the traffic 25-multiple rule was removed with the burst change, Docs/37 D3).

## Entities (نهادها)

رابط پایه: `IBaseEntity` (`Backend/Domain/IBaseEntity.cs`). همه‌ی entityها با `[Table]`/`[Key]` نگاشت می‌شوند.

| Entity file | DB table | Group | Notes |
|---|---|---|---|
| `Domain/Account/Entity/PanelUserEntity.cs` | `PanelUser` | PanelUser | نیمه‌ی پنل از تفکیک `Account` (Docs/22 D1): یوزرنیم یکتا، پسورد هش‌شده، `Owner` (FK خود-ارجاع برای زیرمجموعه)، تماس/تلگرام/`GroupId` (گروه قیمت، Docs/28)/`Type` (نردبان Docs/40)؛ `AccountPrefix` (Docs/42: ریشه‌ی فضای نامِ یوزرنیم‌های VPN آینده؛ پیش‌فرض = یوزرنیم پنل، NULL = فریز ادمینی ساخت اکانت جدید)؛ `Status` از نوع `PanelUserStatus` (0/2). `CalculationMethod` حذف شد (Docs/29). |
| `Domain/Account/Entity/VpnAccountEntity.cs` | `VpnAccount` | VpnAccount | نیمه‌ی VPN: `UserId` (FK به PanelUser)، `RealmId` (NOT NULL)، `Username` یکتای سراسری (قاعده‌ی D3: پیشوندِ `AccountPrefix` مالک + پسوند اختیاری، ≤32 — Docs/42)؛ `VpnPassword`، `Status` از نوع `VpnAccountStatus`، مهرهای هشدار/چرخش. |
| `Domain/Account/Entity/WalletEntity.cs` | `Wallet` | Account | کیف پول؛ `Direction` (Credit/Debit)، `Status`، `InvoiceCode`، `Action` (رشته‌ی تمدید تعویق‌یافته). |
| `Domain/Account/Entity/HistoryEntity.cs` | `History` | Account | لاگ رویدادها روی یک target. |
| `Domain/Account/Entity/ResetPassEntity.cs` | `ResetPassword` | Account | توکن فراموشی پسورد. |
| `Domain/Plan/Entity/RenewalEntity.cs` | `Renewal` | Plan | یک تمدید؛ `IRenewalEntity` را پیاده می‌کند. `RateLimitInMeg`/`RateLimitBurstInMeg` (TINYINT NULL) جفت پایه/burst پهنای‌باندند؛ NULL یعنی نامحدود/بی-burst (Docs/37 D1). |
| `Domain/Plan/Entity/PlanStateEntity.cs` | `PlanState` | Plan | **view-based** (از `TotalPlanState` خوانده می‌شود)؛ خواص محاسباتی دارد؛ `RateLimitBurstInMeg` از view می‌آید (Docs/37). |
| `Domain/Plan/Entity/TrafficDataEntity.cs` | `TrafficData` | Plan | رکورد ترافیک دوره‌ای از radius. |
| `Domain/Plan/Entity/IRenewalEntity.cs` | — | Plan | رابط مشترک `Renewal` و `PlanState`. |
| `Domain/Servers/Entity/ServerEntity.cs` | `Server` | Servers | سرور/روتر؛ `Features` (Flags)، `OsType`، `RealmId`؛ `CapacityBytes` = ترافیک ۳۰روزه‌ی قابل‌فروش **به بایت** (Docs/24 D1 — فقط فرم ادمین گیگابایت می‌گیرد). |
| `Domain/Servers/Entity/RealmEntity.cs` | `Realm` | Servers | گروه سرورها: `Name` (شناسه‌ی سیستمی ≤۱۵ — نمای ادمین/آلارم/لاگ)، `Title` (متن نمایشی به مشتری؛ خالی = fallback به `Name`)، خواصی محاسباتی `DisplayTitle` (Docs/24 D5)، `CapacityOverrideBytes` و آخرین sync. |
| `Domain/Servers/Entity/ProcessEntity.cs` | `Process` | Servers | مجموعه‌ای از اسکریپت‌ها (`Enable`/`Disable`/`Check`). |
| `Domain/Servers/Entity/ScrtipEntity.cs` | `Script` | Servers | یک اسکریپت با `Content` و `OutputPattern` (نام فایل در سورس با غلط املایی `Scrtip` ثبت شده). |
| `Domain/Static/PriceEntity.cs` | `Price` | Static | کاتالوگ عمومی صفحه‌ی اول + `PriceStates`؛ کد قیمت‌گذاری ندارد (Docs/30). |
| `Domain/Plan/Entity/PricingPlanEntity.cs` | `PricingPlan` | Plan | پلن خرید (Docs/29): گروه، محورهای Base/Ceiling و `CalculatorCode` — اسکریپت C# که قرارداد `IPlanCalculator` (`Domain/Plan/PlanQuote.cs`: `PlanQuote Compute(PlanCalcInput)`، محورهای `required`، `null` = نامحدود، `PlanId` میزبان) را پیاده می‌کند و `PriceCalculator` با Roslyn کامپایلش می‌کند. |

### PlanStateEntity computed properties

`PlanStateEntity` (`Backend/Domain/Plan/Entity/PlanStateEntity.cs:7`) چندین ویژگی `[NotMapped]` دارد:

- `TimeLeft` => `ExpirationDate - DateTime.Now` (یک `TimeSpan?`).
- `TrafficLeftPercent` => `100 * TrafficLeft / TrafficLimit`.
- `TimeLeftPercent` => نسبت زمان باقی‌مانده به کل.
- `LastConnectionWasSuccessful` / `LastConnectionMessage` (پر می‌شوند هنگام بررسی اتصال).

## Enums

| Enum | File | Kind | Values |
|---|---|---|---|
| `UserGroup` | `Domain/Account/Entity/UserGroupEntity.cs` | | `Code`، عنوان، `Threshold` (Docs/28). عضویت روی `PanelUser.GroupId` است. |
| `PanelUserType` | `Domain/Account/Model/PanelUserType.cs` | `byte` | نردبان مرتب (Docs/40): `Dependent=0 < Customer=1 < AccountCreator=2 < Manager=3 < Admin=4`؛ گیت فقط با `AtLeast`؛ `Owner ≠ NULL ⇒ Dependent` (DB CHECK + application). جایگزین حذف‌شده‌های `UserTypes`/`AccountRole` (Docs/20 D2 — ستون‌های DB یک release فیزیکی ماندند) |
| `PanelUserStatus` | `Domain/Account/Model/PanelUserStatus.cs` | `byte` | `Active=0`, `Deactivated=2` — فقط محور پنل (Docs/22 D12): ۲ = بلاک لاگین (401). |
| `VpnAccountStatus` | `Domain/Account/Model/VpnAccountStatus.cs` | `byte` | `Active=0`, `Suspended=1`, `Deactivated=2`, `Blocked=3` — محور VPN per-account (Docs/22 D12): ۱ = فقط VPN خاموش (تمدید همان اکانت مسدود)؛ ۲ = ترمینال (رهاشدگی ۴۰ روزه)؛ ۳ = وضعیت سیستمیِ بدهی پس از رد رسید (Docs/15 فاز بررسی، D4): فقط آبشار بدهی می‌گذارد/برمی‌دارد، تمدید/خرید/دانلود کانفیگ با «ابتدا بدهی را تسویه کنید!» رد می‌شود. |
| `BalanceDirection` | `Domain/Account/Model/BalanceDirection.cs` | `short` | Credit / Debit |
| `BalanceStatus` | `Domain/Account/Model/BalanceStatus.cs` | `byte` | وضعیت تراکنش/فاکتور: `Pending=0`, `Completed=1`, `Failed=2`, `Canceled=3`, `Verifying=4`, `Rejected=5` — `Rejected` فقط روی ردیف دبیتِ خریدِ باطل‌شده‌ی آبشار بدهی (Docs/15 D3): در موجودی می‌شمارد و با پول واقعی به `Completed` برمی‌گردد. |
| `EventCategory` | `Domain/Account/Model/EventCategory.cs` | `byte` | دسته‌ی رویداد تاریخچه (مثل `Transaction`) |
| `EventType` | `Domain/Account/Model/EventType.cs` | `byte` | نوع رویداد (مثل `Information`) |
| `ServerFeature` | `Domain/Servers/Types/ServerFeature.cs` | `[Flags]` | `Radius=0xFF` (`RadiusDesk=0x1`, `UserManager=0x2`)؛ `Nas=0xFF00` (`Ikev2=0x100`, `Sstp=0x200`, `Ovpn=0x400`, `V2ray=0x800`) |
| `OperatingSystem` | `Domain/Servers/Types/OperatingSystem.cs` | `byte` | نوع OS سرور (مثلاً `Mikrotik`) |
| `ScriptType` | `Domain/Servers/Types/ScriptType.cs` | `byte` | `Disable=0`, `Enable=1`, `Check=2` |
| `ConnectionState` | `Domain/Plan/Model/UserConnectionBinding.cs` | — | وضعیت اتصال کاربر |
| `PriceStates` | `Domain/Static/PriceEntity.cs` | — | وضعیت آیتم قیمت |

> نکته‌ی کلیدی: انتخاب سرور Radius با `radius.Features & ServerFeature.Radius` و سپس تطبیق با `ServerFeature.UserManager` / `ServerFeature.RadiusDesk` انجام می‌شود (`Docs/06`).

## Business rules (قواعد کسب‌وکار)

کلاس‌های static خالص در `Domain/*/Business/`:

### `AccountBusiness` (`Domain/Account/Business/AccountBusiness.cs`)

- `MaxDaysDeactivatePlanToDisable = 7` — پس از ۷ روز غیرفعالی، اکانت در ردیوس disable می‌شود.
- `MaxDaysDeactivatePlanToDelete = 40` — پس از ۴۰ روز از ردیوس حذف می‌شود.
- `DelayBetweenWarnings = 20` — حداقل ۲۰ ساعت بین دو هشدار پایان سرویس.
- `OverWarningTime(account)` — آیا هنوز در پنجره‌ی throttle است؟
- الگوهای اعتبارسنجی (regex مولد):
  - `UsernamePattern`: `^[a-zA-Z][a-zA-Z0-9_-]{3,16}[a-zA-Z0-9]$`
  - `EmailPattern`: `^[\w-\.]+@([\w-]+\.)+[\w-]{2,4}$`
  - `MobileNumberPattern`: `^(\+\d{2}|0)\d{10}$`
- `IsReachedMaxInactivityDaysToDisable/Delete` — روزهای گذشته از آستانه را برمی‌گرداند (۰ = هنوز نرسیده).
- موبایل با پیشوند `0` به‌صورت خودکار به `+98` نرمالایز می‌شود.

### `RenewalBusiness` (`Domain/Plan/Business/RenewalBusiness.cs`)

از Docs/29 فقط دو کمکی مانده‌اند: `GetPlanTitle` (متن پلن؛ اتصال نامحدود = «اتصال نامحدود») و `GetTrafficLimitInGig`. `RenewalValidation`/`UserFine` حذف شدند — قواعد «ضریب ۲۵ گیگ / ۳۰ روز» و «زمان از ترافیک» دیگر قاعدهٔ عمومی نیستند: هر پلن پایه و سقف محورهای خودش را دارد (`CK_PricingPlan_*`، `PlanPurchase.EnsureAxis`) و فرمول «روز از ترافیک» فقط در اسکریپت پلن `website` زندگی می‌کند (`WebsitePlanCalculator.Source`: `TimeLimitInDays = 60 + 30 × پکیج‌های ۲۵ گیگ − 5 × Fine(users)`، `Fine` همان جدول قدیمی است — جدول کامل در `WebsitePlanFormulaTest`).

### `PlanStateBusiness` (`Domain/Plan/Business/PlanStateBusiness.cs`)

- `IsFinishing` — درست وقتی `TimeLeftPercent` یا `TrafficLeftPercent` کمتر از **۱۰٪** (`0.1f`) باشد.
- `GetRemainsTitle` — متن فارسی «n گیگ و m روز باقی‌مانده».
- `GetTrafficLimitInGig` / `GetTrafficUsedInGig` / `GetTrafficLeftInGig` — تبدیل بایت به گیگابایت.

### `WalletBusiness` (`Domain/Account/Business/WalletBusiness.cs`)

کمکی‌های کیف پول (موجودی، نیاز به پول برای تمدید). منطق «آیا موجودی کافی است» از طریق `PanelUserEntity.CheckMoneyNeed(balance, estimate, out money_need)` در جریان تمدید استفاده می‌شود (`Docs/11`).

## Repository & service interfaces (اینترفیس‌ها)

پایه‌ی دسترسی داده در `Domain/Repository` و لایه‌های دیگر:

- **Repository base**: `IEditableRepository<T>` (دارای `Save`/`Delete`/`DbContext`/`Events`) روی `DapperRepository<T>` در Infrastructure (`Docs/05`).
- **Domain repository interfaces** (`Domain/*/`):
  - Account: `IPanelUserRepository`, `IVpnAccountRepository`, `IWalletRepository`, `IHistoryRepository`, `IResetPassRepository`
  - Plan: `IRenewalRepository`, `IPlanStateRepository`, `ITrafficDataRepository`
  - Servers: `IServerRepository`, `IRealmRepository`
  - Static: `IPriceRepository`
- **DB context**: `IDbContext` (`BeginTransactionAsync`/`CommitAsync`/`RollbackAsync`) و `IDapperDbContext`.
- **Entity events**: `IEntityEventService` و `IEntityEvent<T>` با رویدادهای `OnSave` / `OnDelete`.
- **Radius sync (dispatch interfaces در Domain)**: `IAccountRadiusSyncService`, `ISessionRadiusSyncService`.

## Cross-cutting (سرویس‌های سراسری دامنه)

- **`IJobContext`** (`Domain/IJobContext.cs`): `Username`، `Target`، `UserId` به‌علاوه‌ی `InjectJobContext(...)` برای تنظیم زمینه‌ی درخواست/تراکنش. پیاده‌سازی Scoped در `Portal/Basical/JobContext.cs`.
- **`IAccessService`** (`Domain/Account/IAccessService.cs`): `CheckAccess(username, target)`، `LoginEvent(username, area)`، `LogoutEvent(username)`. چنداکانتی را با کش `TargetArea|{username}` مدیریت می‌کند (`Docs/08`).

## ER sketch (نمودار ER نهادها)

```mermaid
erDiagram
    Account ||--o{ Wallet : owns
    Account ||--o{ History : "events on (Target)"
    Account ||--o{ Renewal : "renews"
    Account ||--o{ Account : "Owner (subusers)"
    Renewal ||--|| Wallet : "WalletDebit/WalletCredit"
    Account ||..|| PlanState : "computed (view)"
    Renewal ||..|| TrafficData : "cumulative ranges"
    Realm ||--o{ Server : "groups"
    Server ||--o{ Process : "runs"
    Process ||--|{ Script : "Enable/Disable/Check"
    Account }o--|| Price : "catalog only"
```

> `PlanState` و `TotalPlanState` محاسباتی هستند و نه جدول ساده — منطق آن در `Docs/09-database.md`.
