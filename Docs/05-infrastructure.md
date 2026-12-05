# Docs/05-infrastructure.md — Data access & tools

> **English summary**: `Infrastructure` implements repositories on a Dapper base (`DapperRepository<T>` + `EditableRepository<T>`), wraps the local MSSQL in `LocalDbContext`, raises entity events (`OnSave`/`OnDelete`), and hosts the Roslyn `PriceCalculator` (compiles the pricing script stored in `PricingPlan.CalculatorCode` against the typed `IPlanCalculator` contract). Repositories are registered `AddLazyTransient`; the DB context is Scoped and owns transactions.

## Repository base (پایه‌ی repository)

`Backend/Infrastructure/Database/`:

- `DapperRepository<TEntity>(IDapperDbContext)` — خواندن‌های پایه با Dapper.FastCrud.
- **قاعده‌ی FastCrud v3 (3.3.2، Docs/14 H26)**: `Where(...)` و `WithParameters(...)` جمله‌ی قبلی را **جایگزین** می‌کنند، نه الحاق — همه‌ی شرط‌های یک statement در یک `Where` + یک `WithParameters` بیایند؛ فیلتر اختیاری با `(@p is null or col op @p)`، و هر چیز پیچیده‌تر با raw SQL (`QueryAsync`).
- `EditableRepository<TEntity>` (`EditableRepository.cs:9`) — `Save`/`Save(IEnumerable)`/`Delete` را اضافه می‌کند و:
  - روی `Id > 0` عمل `Update` و در غیر این صورت `Insert` انجام می‌دهد.
  - برای مجموعه‌ها حلقه‌ی عملیات تک‌ردیفی `Update`/`Insert`/`Delete` در `Dapper.FastCrud` را اجرا می‌کند و هر ردیف با `CheckTransaction` به `CurrentTransaction` متصل می‌شود.
  - هر نوشتن/حذف را به `IEntityEventService.CallOnSave/OnDelete` گوش می‌سپارد.
  - `DbContext` (از نوع `IDbContext`) را به‌عنوان ویژگی عمومی暴露 می‌کند تا Application بتواند تراکنش باز/commit/rollback کند.
  - اگر تراکنشی باز باشد، statementها با `AttachToTransaction` به آن متصل می‌شوند (`CheckTransaction`).

## Local DB (دیتابیس محلی)

- `LocalDbContext` (`Backend/Infrastructure/Repository/DbContext/LocalDbContext.cs:9`) — `IDapperDbContext` با `SqlConnection` (`Microsoft.Data.SqlClient`) و تراکنش صریح (`BeginTransactionAsync`/`CommitAsync`/`RollbackAsync`).
- Options: `LocalDapperOptions` (`ConnectionString`، `StructureFilesPath`، `DataFilesPath`)؛ با `BindValidateReturn` در start اعتبارسنجی می‌شود.
- به‌صورت Scoped ثبت شده (`Infrastructure/ServiceFactory.cs:22`)؛ هر repo این context را از طریق constructor تزریق می‌گیرد (نه به‌صورت singleton، تا تراکنش per-request بماند).

## Entity events (رویدادهای entity)

- `IEntityEventService` (Singleton) رجیستر/حذف/فراخوانی handlerها را مدیریت می‌کند.
- `IEntityEvent<T>` با دو رویداد `OnSave` و `OnDelete` از طریق `EditableRepository.Events` در دسترس است.
- consumer فعلی: هیچ repository عملیاتی handler ثبت نمی‌کند (فقط `PriceRepositoryMoq` در تست‌ها mock می‌کند)؛ `PriceCalculator` به آن وابسته نیست و اسکریپت هر پلن را تا restart نگه می‌دارد.

## Transactions (تراکنش‌ها)

پیاده‌سازی `IDbContext` روی `LocalDbContext`:

- تنها یک تراکنش همزمان مجاز است (`"A transaction Already opened"`).
- `CommitAsync`/`RollbackAsync` پس از اجرا `currentTransaction` را null می‌کنند.

همین الگو روی `RadDbContext` (MySQL) نیز پیاده شده (`Docs/06`).

## Price calculator (محاسبه‌گر قیمت پویا)

`PriceCalculator` (`Backend/Infrastructure/Services/PriceCalculator.cs`، Singleton، پیاده‌ساز `IPriceCalculator`) — **کامپایل runtime اسکریپت C# که در `PricingPlan.CalculatorCode` ذخیره شده** با `Microsoft.CodeAnalysis.CSharp` (قرارداد: Docs/29 «قرارداد محاسبه‌گر»):

1. `GetCalculator(plan_id, code)` اسکریپت را **یک‌بار per plan per process** زیر یک `Lazy<T>` (`ExecutionAndPublication`) کامپایل می‌کند: زیر همزمانی فقط یک compile، و خطای compile/قرارداد در `Lazy` کش می‌شود (همان exception هر بار). اولین اسکریپت تا restart می‌ماند؛ اسکریپت متفاوتی که بعداً برسد یک‌بار با `Log.Warning` گزارش و نادیده گرفته می‌شود (IDEAS 1).
2. در یک `CSharpCompilation` (reference = همه‌ی assemblyهای بارگذاری‌شده با `Location`، `OptimizationLevel.Release`) کامپایل، در `MemoryStream` emit، و با `AssemblyLoadContext.Default.LoadFromStream` بارگذاری می‌شود — Default برای اینکه type identity `PhotonBypass.Domain` با میزبان یکی باشد.
3. **قرارداد کد**: کلاس `Calculator : IPlanCalculator` با constructor عمومی بدون پارامتر و بدون state (یک instance بین همه‌ی requestهای آن پلن مشترک است). کلاس نبودن / interface را پیاده نکردن / کامپایل نشدن → `UserException` با پیام راهنما (diagnostics در detail).
4. فراخوانی مستقیم `Compute(PlanCalcInput) → PlanQuote` — بدون JSON و بدون reflection؛ `PlanId` توسط میزبان stamp می‌شود. **پس‌شرط خروجی** (`EnsureValid`): `Price ≥ 0` و هر محور غیر-null یک محدودیت واقعی (`Days > 0`، `Connections ≥ 1`، `TrafficBytes > 0`، `1 ≤ Bandwidth ≤ 255`)؛ burst (Docs/37 D2): `null` یعنی بدون burst، ست باید پایه داشته باشد و `پایه ≤ BandwidthBurst ≤ 255`؛ وگرنه `UserException`؛ exception خودِ فرمول بدون wrap می‌ماند (500). `PlanCalcInput` پنج ورودی وضعیت دارد (`StateUsers/Days/TrafficBytes/Bandwidth` + `StateBandwidthBurst` — Docs/37 D8).
5. اسکریپت پلن `website`: `WebsitePlanCalculator.Source` (mirror: بلاک refresh گاردشده در `PricingPlan.sql` — Docs/35 D6 + گارد پیش-burst Docs/37 §۵؛ تست mirror هر دو را به هم پین می‌کند).
6. `PlanCalculatorWarmup` (`IHostedService`، رجیستر کنار `UserGroupBackfill`) همهٔ پلن‌ها را در startup کامپایل می‌کند؛ خطای DB یا اسکریپت فقط لاگ می‌شود و host بالا می‌آید.

```mermaid
flowchart LR
    APP[IPlanPurchase.Quote] -->|plan_id + CalculatorCode + PlanCalcInput| PC[PriceCalculator singleton]
    WU[PlanCalculatorWarmup - startup] -->|GetCalculator for every plan| PC
    DB[(PricingPlan.CalculatorCode)] -. read by PlanPurchase .-> APP
    PC -->|Lazy per plan_id: Roslyn CSharpCompilation| ASM[In-memory Assembly - default ALC]
    ASM -->|IsAssignableFrom IPlanCalculator| CALC[IPlanCalculator instance - cached per plan]
    CALC -->|Compute input → PlanQuote| PC
    PC -->|EnsureValid, quote with PlanId| APP
```

> امنیت: اسکریپت از دیتابیس می‌آید و در پروسِس برنامه با full trust اجرا می‌شود — فقط ادمین باید بتواند ردیف `PricingPlan` را ویرایش کند.

## Implemented repositories (repoهای پیاده‌سازی‌شده)

در `Backend/Infrastructure/Repository/` (همگی `AddLazyTransient` در `Infrastructure/ServiceFactory.cs`):

| Repository | Entity | Thisترفیس |
|---|---|---|
| `AccountRepository.cs` | `Account` | `IAccountRepository` |
| `WalletRepository.cs` | `Wallet` | `IWalletRepository` |
| `HistoryRepository.cs` | `History` | `IHistoryRepository` |
| `ResetPassRepository.cs` | `ResetPassword` | `IResetPassRepository` |
| `RenewalRepository.cs` | `Renewal` | `IRenewalRepository` |
| `PlanStateRepository.cs` | `PlanState` (از view) | `IPlanStateRepository` |
| `TrafficDataRepository.cs` | `TrafficData` | `ITrafficDataRepository` |
| `ServerRepository.cs` | `Server` | `IServerRepository` |
| `RealmRepository.cs` | `Realm` | `IRealmRepository` |
| `PriceRepository.cs` | `Price` | `IPriceRepository` |

همچنین در همین پروژه:
- `AccountRadiusSyncService` و `SessionRadiusSyncService` (dispatchers ردیوس — `Docs/06`).
- `PriceCalculator` (کامپایلر اسکریپت قیمت‌گذاری — بخش «Price calculator»).
- `ServerEntityExtension.RunJob` (اجرای موازی روی لیست سرورها).

## Layering diagram (نمودار لایه‌بندی)

```mermaid
flowchart TB
    APP[Application services]
    RI[Repository interfaces - Domain]
    IMPL[EditableRepository impls - Infrastructure]
    CTX[LocalDbContext - SqlConnection]
    SSMS[(Local MSSQL)]
    RAD[Radius adapters - RadiusDesk/MikrotikRadius]
    RADDB[(RadDbContext - MySQL)]
    APP --> RI
    RI -.implemented by.-> IMPL
    IMPL --> CTX --> SSMS
    APP --> RAD --> RADDB
    IMPL -.events.-> EE[IEntityEventService]
```
