# AGENTS.md — Photon-Bypass

> **Who this is for**: AI coding agents (and humans) who need to change this codebase safely.
> Read this file first; it is the single entry point. Then follow the links in [Index](#index) for depth.
>
> **برای چه**: agent‌های ویرایش کد و درک کسب‌وکار. این فایل را ابتدا بخوانید و سپس لینک‌های فهرست را پیگیری کنید.

---

## What is this

**Photon-Bypass** is a self-hosted platform for selling and managing VPN accounts. It exposes two websites from one backend:

- a public **Home** page (advertisement / plan listing), and
- a **Profile** area where end-users view usage, renew plans, edit their account, and download VPN config.

External resources the backend talks to: the **local MSSQL database**, the **Radius server** (RadiusDesk = FreeRADIUS/MySQL + Web API, and/or **Mikrotik UserManager** via tik4net + SSH), the **Mikrotik routers** (direct SSH), an **email server**, and **Telegram** (social channel, runtime-selected — WhatsApp adapter later). Background jobs (Quartz) periodically sync traffic, send warnings, deactivate stale accounts, and check server capacity.

**این چیست**: پلتفرم فروش و مدیریت اکانت VPN با دو سایت (صفحه تبلیغاتی + پروفایل کاربر). منابع خارجی: دیتابیس محلی، سرور Radius (RadiusDesk و/یا Mikrotik UserManager)، روترهای Mikrotik، ایمیل، واتساپ. کارهای پس‌زمینه همگام‌سازی ترافیک/هشدار/غیرفعال‌سازی را انجام می‌دهند.

---

## Repo map

```mermaid
flowchart LR
    Root["Photon-Bypass/"] --> Backend["Backend/ (.NET 8 solution)"]
    Root --> Frontend["Frontend/ (Angular 19 + CoreUI)"]
    Root --> Database["Database/ (MSSQL scripts)"]
    Root --> Architecture["Architecture/ (legacy design notes)"]
    Root --> Design["Design/ (page mockups)"]
    Root --> Docs["Docs/ (generated agent docs)"]
    Root --> Scripts["Scripts/ (deploy tooling)"]
```

| Path | Role |
|---|---|
| `Backend/Photon-Bypass.sln` | .NET 8 solution, the application core |
| `Frontend/` | Angular SPA (CoreUI 5 + Angular Material + Chart.js) |
| `Database/LocalDatabase/` | MSSQL schema + seed + key view (`TotalPlanState.sql`) |
| `Architecture/` | Original Persian design docs (`structure.md`, `analyse.md`, `TODO.md`) |
| `Design/` | Page mockup images |
| `Docs/` | **This documentation set** (generated, agent-focused) |
| `Scripts/` | First-release deploy script (`deploy.sh`: ordered DB install + `DeployCli` admin bootstrap); logs under `Scripts/logs/` (gitignored) |

> Note: `Backend/Administration/` exists on disk but is **not** part of the solution (orphan folder, empty controllers). `Backend/Tik4net/` holds the vendored `tik4net` library (solution folder `Tik4net`), not `ThirdParty/`.

---

## Stack

**Backend** (.NET 8): ASP.NET Core minimal hosting, Dapper (`Dapper.FastCrud`), Serilog, Quartz.NET, JWT (`System.IdentityModel.Tokens.Jwt` + `JwtBearer`), Roslyn (`Microsoft.CodeAnalysis.CSharp`) for dynamic pricing, `tik4net` (Mikrotik API), `Renci.SshNet` 2026.0.0 (SSH sessions + loopback port-forwards), `MySql.Data` (Radius MySQL), `Microsoft.Data.SqlClient` (local MSSQL), `SkiaSharp` (image/cert handling).

**Frontend**: Angular 19 (standalone components), CoreUI 5 layout, Angular Material, Chart.js (`@coreui/angular-chartjs`), `lodash-es`.

**تکنولوژی**: بک‌اند .NET 8 با Dapper/Serilog/Quartz/JWT/Roslyn/tik4net/SSH.Net. فرانت Angular 19 + CoreUI 5 + Angular Material + Chart.js.

---

## Build & run

**Backend**

```bash
dotnet build Backend/Photon-Bypass.sln
dotnet run --project Backend/Portal          # dev host, HTTP proxy target is :5226
```

The Portal dev port is `5226` (matches `Frontend/proxy.conf.json`). The `Admin` host is an identical skeleton (`Admin/Program.cs`) that reuses Portal services plus an empty `AddAdminServices`.

**Frontend**

```bash
cd Frontend
yarn install      # or npm install
yarn start        # ng serve, dev server with proxy to :5226
yarn build        # production build
```

**Database** (MSSQL, database name `FastBypass` / scenario DB `FastBypass_DbScenario`): run `Database/LocalDatabase/Database.sql` first, then the remaining `.sql` files in that folder. Every release re-applies the same idempotent batch: tables use `CREATE IF NULL`, and since the pricing-group release (Docs/28) a change to an **existing** database is a one-time guarded block inside its script (`COL_LENGTH` / `sys.*` checks — `Price.State`, dropped legacy columns; the list is in [Docs/09](Docs/09-database.md) «مهاجرت داده»). Foreign keys define the run order (the test initializer sorts the folder topologically). Connection string lives in `Backend/Portal/appsettings.json` under `LocalDatabaseOptions:ConnectionString`.

**Test**

```bash
dotnet test Backend/Photon-Bypass.sln        # xUnit + Moq + FluentAssertions
cd Frontend && yarn test                      # Karma + Jasmine
# backend by the infrastructure a test class needs (single quotes: ! is history expansion in bash)
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm'                      # everything but the VirtualBox tier
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite!=Vm&Prerequisite!=Mssql'   # no SQL Server either
dotnet test Backend/Tests/Tests.csproj --filter 'Prerequisite=Vm'                       # the VirtualBox tier alone
```

A filtered run is a development aid: the baseline and a PR-complete run stay unfiltered, and a missing prerequisite is a failure, never a skip. A shell that forbids `&` in a command takes the same expression from a temporary `.runsettings` file (`--settings`, [Docs/18-test-coverage.md](Docs/18-test-coverage.md) §2).

**Coverage** (report-only, no threshold — commands, baseline and traceability matrix live in [Docs/18-test-coverage.md](Docs/18-test-coverage.md)):

```bash
# backend (coverlet + reportgenerator, pinned via .config/dotnet-tools.json)
rm -rf Backend/Tests/TestResults
dotnet test Backend/Tests/Tests.csproj \
  --collect:"XPlat Code Coverage" --results-directory:Backend/Tests/TestResults
dotnet tool restore
dotnet reportgenerator \
  -reports:"Backend/Tests/TestResults/*/coverage.cobertura.xml" \
  -targetdir:"Backend/Tests/TestResults/coverage-report" \
  "-reporttypes:TextSummary;Html"
# frontend (Firefox required)
cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless --code-coverage
```

> Governance: any PR that adds/changes tests or introduces a new flow/decision updates its row in `Docs/18-test-coverage.md` (§4 matrix) in the same PR.

> App secrets and the JWT signing key are **not** in the base `Backend/Portal/appsettings.json` — test fixtures live in `appsettings.Development.json` (which also sets `ServerConfigOptions:Path` → `Backend/.server-config`, gitignored: the dev host has no vhost `private/` folder to derive the server-config folder from) (and `Backend/Tests/appsettings.json` for the test host; test-only keys like `LocalDatabaseOptions:StructureFilesPath`/`DataFilesPath` and `VirtualBoxOptions:AppPath` live in the Tests project too). Production values live in `private/secrets.json` in the Plesk vhost (loaded per-key over appsettings by `AddPleskPrivateSecrets`; `RequiredSettingsGuard` blocks startup in every environment while a required key (`Issuer:Code`, `LocalDatabaseOptions:ConnectionString`) is missing, and outside Development also requires a fully enabled `EmailOptions` — [Docs/19-deploy-runbook.md](Docs/19-deploy-runbook.md)). Do not copy secret values into docs or logs; reference by config key name only. See [Docs/12-current-state.md](Docs/12-current-state.md) for the security TODOs.

---

## Architecture in 60 seconds

Layered DDD. One composition root chains six registrations in strict order:

`Backend/ServiceFactoryHandler/ServiceFactoryHandler.cs:13` → `AddAppServices`:

```
AddServerBridgeServices → AddInfrastructureServices → AddRadiusDeskServices
  → AddMikrotikRadiusServices → AddXuiPanelServices → AddOutSourceServices → AddApplicationServices
```

Each host then layers its own slice: `Portal` → `AddLogService().AddAppServices().AddPortalServices()`; `Admin` → `…​AddPortalServices().AddAdminServices()` (Admin currently just clones Portal).

```mermaid
flowchart TB
  subgraph Hosts
    Portal["Portal/Program.cs"]
    Admin["Admin/Program.cs (stub)"]
  end
  Portal --> App["AddAppServices (ServiceFactoryHandler)"]
  Admin --> App
  App --> SB["ServerBridge<br/>SSH, Tik4Net, API, Email"]
  App --> Infra["Infrastructure<br/>Repos + MSSQL + PriceCalculator"]
  App --> RD["RadiusDesk<br/>(MySQL + Web API)"]
  App --> MR["MikrotikRadius<br/>UserManager + direct SSH"]
  App --> OS["OutSource<br/>Email + Social (stub)"]
  App --> AppL["Application<br/>Use-cases + Quartz JobInterval"]
  Portal --> PortalS["AddPortalServices<br/>JWT, MVC, AccessService, JobContext"]
  Admin --> AdminS["AddAdminServices<br/>(empty)"]
```

Critical cross-cutting conventions:

- **`Lazy<T>` everywhere**: `Shared/Tools/LazyDependencyInjections.cs` registers both a service and a `Lazy<TService>` via `AddLazyScoped` / `AddLazyTransient` / `AddLazyKeyedTransient`. Most constructors inject `Lazy<IRepo>` to break dependency cycles.
- **Keyed DI for dual Radius**: the Radius backend is selected at runtime. `AccountRadiusSyncService` and `SessionRadiusSyncService` resolve `[FromKeyedServices(RadiusType.RadiusDesk)]` or `[FromKeyedServices(RadiusType.UserManager)]` of `IInfra*RadiusSyncService`, then dispatch on `server.Features & ServerFeature.Radius`. Never call a concrete Radius implementation directly.
- **Options validation on start**: `BindValidateReturn<TOptions>()` binds + validates (data annotations) + `ValidateOnStart`. Used for `LocalDapperOptions`, `EmailOptions`, `ManagementOptions`.
- **Multi-account (`target`)**: every authorized request flows a `target` (query or body). `ResultHandlerController.LoadJobContext(target)` checks access through `IAccessService` (an `IMemoryCache` set keyed `TargetArea|{username}` at login). Read account context from `IJobContext.Target`, not the raw query param.

**معماری در ۶۰ ثانیه**: لایه‌بندی DDD با یک ریشه DI (`ServiceFactoryHandler.cs:13`). دو سرور Radius به‌صورت keyed DI انتخاب می‌شوند. همه‌جا `Lazy<T>` تزریق می‌شود و گزینه‌ها روی start اعتبارسنجی می‌شوند. چنداکانت با پارامتر `target` و کش `IAccessService` مدیریت می‌شود.

---

## Quality bar (mandatory)

Every change — analysis, design, and code — must meet a fully professional standard:

- **Professional process**: analyze and design before coding. Understand the existing architecture, follow it, and never bypass the layered DDD boundaries described above.
- **Design patterns & clean code**: apply well-known design patterns appropriately (do not reinvent or over-engineer), and keep code clean — meaningful naming, small focused units, no duplication, no dead code, no magic values.
- **Performance & scalability**: consider performance and scalability implications of every change (query cost, N+1, allocation in hot paths, caching, async I/O, job scheduling). Prefer solutions that scale with more users, accounts, and servers.
- **Maintainability at minimal cost**: build so future maintenance and extension are easy and defect-free — modular, loosely coupled, testable, and consistent with existing conventions. Refactor nearby code when touching it leaves it worse than you found it.
- **Commit granularity**: land a feature as small, themed commits (schema/entity → application → API/frontend → tests/docs). A one-shot landing of dozens of files makes review expensive and defect-prone — the idea-1 branch needed a whole second review session for 20 findings (Docs/30 §«بازبینی»).
- **Documentation-first as the positive pattern**: record design decisions in a numbered `Docs/` decision record before or with the code, and update `AGENTS.md` plus every affected `Docs/` file in the same change. Docs/28–30 of idea 1 are the model to repeat — the docs of a change are part of the change, not an afterthought.

**استاندارد کیفیت (الزامی)**: تحلیل، طراحی و کدنویسی باید کاملاً حرفه‌ای انجام شود؛ اصول design pattern و clean code به‌درستی رعایت شوند؛ به نکات پرفورمنسی و مقیاس‌پذیری دقت شود؛ و پروژه طوری پیش برود که نگهداری و توسعه‌ی بعدی بدون اشکال و با کمترین هزینه ممکن باشد.

**دو قاعده‌ی فرایندی (الزامی)**: قابلیت با کامیت‌های خرد و موضوعی land شود، نه یک‌جای ده‌ها فایل (هزینهٔ بازبینی؛ نشانه: جلسهٔ بازبینی دوم ایده ۱ با ۲۰ ایراد). و مستندسازی قبل/هم‌زمان با کد در `Docs/` (سند تصمیم شماره‌دار) ثبت و در همان تغییر به‌روز شود — الگوی Docs/28–30.

---

## Conventions for safe edits

| If you want to… | Do this |
|---|---|
| Register a new service | Add it to the matching project's `ServiceFactory.cs`. Use `AddLazy*` from `Shared/Tools/LazyDependencyInjections.cs`. |
| Add a Repository | Implement `IEditableRepository<T>` on `DapperRepository<T>` base; register `AddLazyTransient<IRepo, Repo>()` in `Infrastructure/ServiceFactory.cs`. Map entity with `[Table]`/`[Key]`. |
| Reference a panel user from an entity or parameter | Name it `UserId` (as in `VpnAccount.UserId`, `Wallet.UserId`). "Account" always means a VPN account (`VpnAccountId`, the `accountId` API param) — never name a panel-user reference `AccountId`. |
| Show a realm to a customer | Render `RealmEntity.DisplayTitle` (`RealmChoiceModel.Title`, `RealmTitle` on account rows). `Realm.Name` is the ≤ 15-char system identifier and stays on admin views, alarms and logs (Docs/24 D5–D7). |
| Set a server capacity, or seed a server through raw SQL | `Server.CapacityBytes` is bytes, `1 .. 1 PiB`; only the admin form takes GB (`1024³`) and converts. In raw SQL the `Config` JSON keys must be PascalCase (`SshConfig`, `WebApiConfig`, `Ssl`, …): the parser is case-sensitive and silently ignores camelCase (Docs/09). |
| Need an account's current plan state | Read `PlanState` — exactly one row per VPN account (its latest renewal; an account with no renewal is listed with NULL plan columns). `RenewalId` (NULL = no renewal) is the only "has a plan" signal: every plan column is nullable since Docs/29 and NULL there means unlimited — never derive "has a plan" from a limit column. `TotalPlanState` is per-renewal (`RowNumber` 1 = latest) and is never one-row-per-account: never re-derive "latest" from it in repository SQL — join `PlanState`. |
| Touch a wallet balance or a receipt | The counted-balance rule lives in one SQL fragment, `WalletRepository.CountedRowSql` (mirrored in `WalletRepositoryMoq.CountedBalance`): `Completed`/`Rejected` rows always count, a `Verifying` row counts only while the user has no rejected purchase (Docs/15 review phase, note 4). Every balance consumer goes through `IWalletRepository.GetBalance` — never re-sum wallet rows elsewhere; the debt cascade's shortfall uses the strict balance (`include_verifying: false`). List columns with balances use the batch `IWalletRepository.GetBalances(ids)` — admin user list, receipts queue — never a wallet join elsewhere (the user list reads it for admins only; managers get no `balance` key at all — `WhenWritingNull`). **No invoice read selects the receipt blob/text (`VARBINARY(MAX)` — Docs/15 D8): ordinary reads use the explicit `InvoiceRepository.ReadColumns` list, `InvoiceEntity.HasReceipt` derives from `ReceiptAt`, and only `GetReceiptImage` (the admin `receipt-image` endpoint) loads the bytes.** `BalanceStatus.Rejected` goes **only** on purchase debit rows. Review endpoints (`approve-receipt`/`reject-receipt`) and `WalletApplication.Adjust` call `IDebtCascadeService`: repo steps inside the caller's open transaction, radius sync + History through `ApplyAfterCommit` after the commit, under `IAccountSettlementGate.RunExclusively(payer)`. |
| Show a byte amount (capacity or traffic) | Bytes are the only wire/database unit. Input forms use a fixed GB unit (`gigabytesToBytes`/`bytesToGigabytes`); every list, tooltip and report prints the largest fitting unit through one formatter — `printCapacity` (server capacity) / `printTraffic` (account traffic), both the same 1024 ladder. Never print raw bytes and never re-implement the ladder (Docs/24 D8; account plan lines go through `accountSummary`). |
| Show or take a money amount | Toman is the only wire/database unit (Docs/35): `Wallet.Amount`, `Invoice.TotalPrice/WalletDeduction/Payable`, `History.Price`, `UserGroup.Threshold` and the calculator scripts' `PlanQuote.Price` are all real Toman — never scale a value on either side of the API. Every display prints the number 1:1 through `printMoney` (fa-IR digits, `Number.isFinite` guard); the only converted surface is the admin users-list balance column, ÷1000 through `printHezarToman` with the «هزار تومان» label — never re-implement either. Money inputs are Toman and go to the wire unchanged. Amounts and balance sums stay INT (`IssueTopUp` is capped at 5,000,000 so a wallet's net SUM stays far inside INT — Docs/35 D8). |
| Build or restyle a form field, a hint, a mode toggle, or set a color in the frontend | Follow the Docs/38 canonical patterns: auth pages = `c-input-group` with icon prepend + placeholder; admin modal forms = `cLabel` above the field + `cFormControl` (grid `row g-3`); input-group is reserved for icons, units, prefix/suffix (the VPN-username prefix) and actions — never for long Persian labels. Block-level hints go in `c-callout`, mode toggles in `btn-check` + `cButton` label, booleans in `form-switch`. Colors come from `--cui-*` variables — no raw hex outside `_theme.scss` and brand colors, and never the CoreUI-v5-dead `bg-light-*` classes. Every phase-executing session records its result in Docs/38 §5. |
| Move a VPN account in or out of `Blocked` | Only `DebtCascadeService` sets/clears `VpnAccountStatus.Blocked` (CAS `SetStatusFrom`: Blocked replaces only Active; Active only from Blocked). `set-account-status` refuses `Blocked` and refuses `Active` on an account with a rejected purchase; panel `set-status` skips such accounts on reactivation. Blocked accounts are excluded from the hourly monitoring list and the sweep treats them as invalid (disabled) — the sweep never re-enables. |
| List a user's VPN accounts, or render an account status badge | User-facing lists (login, `get-user`/`full-info`, `GET /api/vpn/accounts`) go through **one** read — `GetAccountsOverview([username])` + `UserVpnAccountModel.Of` — and include **every** status, `Deactivated` included (Docs/31 D1: the switcher must offer the revival target; the sweep/threshold paths keep `GetVisibleBy*`). The badge is the **display state** from the shared helper (`accountStatusTitle`/`accountStatusColor` in `@services/message-handler/account-status.ts`): the four stored statuses plus the derived «اتمام پلن» that replaces «فعال» while the account is Active and its plan is spent (`planExhausted`, computed server-side by `PlanStateBusiness.IsExhausted`). Per-account dashboard widgets render only for `status === Active` (`UserService.hasOperableAccount`). |
| Renew a `Deactivated` (abandoned) VPN account | Allowed, and it **revives** it (Docs/31 D3, amending Docs/22 D12): issuance accepts the account, the settlement performs `SetStatusFrom(id, Deactivated→Active)` inside its transaction and re-provisions (`SyncUserAndActive`/`MigrateUserRealm` — both adapters upsert a user the 40-day sweep removed). Suspended (D-A) and Blocked (debt) are still refused at issuance. |
| Change wallet/renewal/invoice SQL | Add a real-database test next to `ReceiptReviewRepositoryTest` (`OutSourceLevelServiceInitializer` + `DbScenario`): the catalog is shared by the class, so seed unique usernames and assert containment for grouped queries. Pass TINYINT parameters as `byte` (SqlClient has no `sbyte` mapping). |
| Add a test class | Its prerequisite tag follows its harness: scenario classes inherit `Vm` from `HttpHandler`; a member of a VM collection or a real-database class carries `[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]` / `.Mssql` itself, like its neighbours; anything else stays untagged and thereby claims to need no infrastructure. `PrerequisiteTagTest` fails on a class whose tag disagrees with its harness. Never skip a test for a missing prerequisite — leave it out of a run with the filter instead. |
| Add an API endpoint | Inherit `ResultHandlerController`, call `LoadJobContext(target?)`, return `ApiResult`/`ApiResult<T>`. Use `SafeApiResult(...)` to normalize. A body/query-binding DTO that the action unpacks (never passed to Application as an object) is a `*Request` class in `Backend/Portal/Requests/` — one class per file, never inline in the controller (`PhotonBypass.Portal.Context` no longer exists); a payload the application takes as an object stays in `Application/<Area>/Model/` (Docs/08 §Request DTOs). |
| Throw a user-facing error | `throw new UserException(message, detail, httpCode)` — the message is shown to the user on both transports (in-band `ApiResult` and the exception-middleware body, both serialize camelCase — Docs/32 D2); `detail` is dev-only. `UserException` is the only user-visible error level and logs `Log.Warning`; everything else is a system error (500 + the fixed message + `Log.Error` — Docs/32 D1/D4). |
| Add a background task | Hook into `Application/Management/JobInterval.cs` (Quartz, 60-min) or register a new Quartz job. |
| Talk to Radius | Go through `IAccountRadiusSyncService` / `ISessionRadiusSyncService` (Infrastructure dispatchers). Never instantiate `RadDbContext` or `tik4net` directly in Application code. |
| Run your own/probe clients on a Photon-managed server | Photon sweeps only accounts that have a `PlanState` row: the hourly `DeactivateInvalidRadiusUsers` disables listed panel usernames through `IInfraAccountRadiusSyncService.SweepDeactivateUsers` (x-ui and User Manager alike) and never touches an unknown client, so `probe` is safe from the sweep. It is still taken over if a panel account is registered under the same name (`SyncUserAndActive`): give your clients an email containing a dot (e.g. `ops.probe` — a dot cannot occur in a VPN username) or keep them on a separate inbound (Photon only reads `WebApiConfig.InboundId`). Never filter by name shape in the targeted sync paths — VPN usernames run to 32 chars (Docs/17 D17). |
| Change pricing | Code lives in the DB (`PricingPlan.CalculatorCode`) and is Roslyn-compiled into a stateless class `Calculator : IPlanCalculator` with `PlanQuote Compute(PlanCalcInput)`. Every `PlanQuote` axis is `required` — write `null` explicitly for unlimited; `PlanId` is stamped by the host. The host checks the output: `Price ≥ 0`, and a set axis is a real limit (`Days > 0`, `Connections ≥ 1`, `TrafficBytes > 0`, `1 ≤ Bandwidth ≤ 255`); the burst axis (Docs/37 D2) lives only in the calculator — `BandwidthBurst = null` means no burst, a set one needs its base and stays `base ≤ burst ≤ 255`, and there is no burst column on `PricingPlan` and no burst user input. A contract break is a compile error (`UserException`, diagnostics in the detail). One script per plan per process: it is compiled once, at startup (`PlanCalculatorWarmup`) or on first use, and an edit needs a restart (a changed script is reported once in the log). The website script is mirrored in `WebsitePlanCalculator.Source` and the guarded refresh block in `PricingPlan.sql` (its guard matches every pre-burst script text, so the hezar→Toman→burst chain completes in one batch run — Docs/37 §5) — change both; `PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource` pins them. See [Docs/05-infrastructure.md](Docs/05-infrastructure.md), [Docs/29-pricing-plans.md](Docs/29-pricing-plans.md). |
| Offer a plan choice in the purchase flow | `GET /api/plan/plans` (`IPlanApplication.Plans` → `PlanPurchase.List`) carries the axis bounds; a **null bound pair = open axis** — the form disables that menu and never sends the value, the calculator decides it (Docs/34 D1/D9). Options are multiples of the base up to the ceiling (traffic in whole GB, capped at 32767). The picker is the shared `ChoiceCardsComponent`; a stale renewal re-picks realm then plan, a normal renewal shows plans only, a first purchase realm then plan. The axis rows are the shared `AxisButtonsComponent` (Docs/36): time/traffic render as a contiguous colored ribbon, users/bandwidth as evenly spread buttons, one row per axis, horizontal scroll when the options overflow; an open axis shows a muted strip with the calculator's value — except bandwidth, whose row is hidden entirely when open. The bandwidth axis sends Mbps integers seeded from `PlanInfoModel.Bandwidth`. Estimate must stay priced exactly like the purchase (`PlanApplication.Estimate` mirrors `Renewal`/`NewAccount`: realm, live `State*`, selectability) — never quote with different inputs than the invoice will use. |
| Settle a plan purchase | The limits come from the invoice quote — `Invoice.PlanId` + the `Quote*` columns, read only through `PurchaseLimits.From` — and are never quoted again at settlement. `Invoice.Action` only routes (`PurchaseActionBuilder`: `{vpn}t`, `n|{vpn}t|{owner}o|{realm}r`); never put a limit back into it. The `u/d/g` tokens are a legacy fallback for invoices issued before the quote snapshot (they carry no burst — a legacy invoice settles without one, Docs/37 D1). |
| Create or edit a pricing plan | Through the admin catalog only — `/plans` + `/api/pricing-plan` (`IPricingPlanApplication`): name/group are create-only, axis pairs are validated with friendly messages before the table's CHECKs, the script is compile-checked at save through `IPriceCalculator.ValidateScript` (an uncached one-off — never through `GetCalculator`, which returns the plan's *live* script and logs a bogus change warning), and plan + realm rows are written in one transaction. The editor also has a calculator tester (Docs/33 D10): `POST /api/pricing-plan/test` runs the textarea's **draft** script through `IPriceCalculator.TestScript` — the same uncached one-off semantics as `ValidateScript`, never the per-plan cache — with the admin's input and returns the full `PlanQuote` under the same `EnsureValid` contract a purchase applies. Deleting: the website plan and any invoiced plan are refused (`AnyInvoice` — `Invoice.PlanId` has no FK). Several active plans per group are storable by design (no single-active guard, Docs/33 D2) — the Docs/34 card picker takes the customer's choice; only a client that still sends no `PlanId` gets «پلن خرید مشخص نشده است!». |
| Read a wallet threshold | Through `IGroupThreshold` by `user_id` (`ThresholdOf` / `PurchaseFloor`) — never from options and never through the active-user lookup: a deactivated debtor keeps the floor of their group. |
| Run scripts on a NAS | Use `IProcessService` with a `ProcessContext` (shared variable bag). Variables are injected via `{key}` and validated against `^[ \-\.\w\d]+$`. See [Docs/07-server-bridge.md](Docs/07-server-bridge.md). |
| Touch a server's configuration or SSH key | The config lives as files, not in the DB: `IServerConfigStore` keeps `<id>.config` (camelCase JSON, hand-editable) and `<id>.key` in `ServerConfigOptions:Path` or `<vhost>/config/` beside `private/` (Docs/20 §8 D7–D12). `ServerEntity.Config` is attached by `ServerRepository` on every entity-returning read — never write it through `Save`, and never touch `JsonConfig` (legacy column, read only by the startup sweep). The **SSH private key is never part of the config content** (D5): no `sshConfig.privateKey` in a payload (400), no key in a GET/textarea/file/log; it travels only via `set-ssh-key` or the `sshKey` field beside a `config`. Secrets shown to an admin go through `ServerConfigMask` (`Mask` on read, `Restore` on write, sentinel `••••••`). Tests: unit-level hosts get `ServerConfigStoreMoq` (no file IO); scenario/DB fixtures get a per-fixture temp folder (`Factory.ConfigDirectory`). |
| Reach a server whose management API listens on loopback | Follow [Docs/25-server-channel.md](Docs/25-server-channel.md): the row's `Config.Transport` is `SshTunnel` — SSH key, pinned host key, loopback port-forward; never a database and never a public listener for management traffic. `Direct` (the default, also for rows without `Transport`) stays for servers whose API is reachable as configured. Learn a missing pin with the admin connection test (`POST /api/server/test-connection` — the discovery connect stops before authentication). |
| Open an SSH session to a server | Only through the handlers. Commands: `ISshHandler.ConnectTo(server)`; x-ui: its `HttpClient` comes from `IXuiHttpClientProvider`; User Manager: `ITik4NetHandler.ConnectTo`. Nothing outside `Backend/ServerBridge/Tunnel/` touches `ISshTunnelPool`, `SshClient` or `ForwardedPortLocal`. |
| Run a command over SSH | `ISshHandler.ConnectTo(server)`, then `using var connection` and `connection.Execute(command, out result)`. `false` = the command failed (non-empty stderr, positive exit status, or on RouterOS an error line on stdout) with the text in `result` — the same on both transports. Only a timeout and a lost connection throw. |
| Recover from a dead tunnel | On the forward path call `ISshTunnelPool.Fault(server.Id, session.Generation, reason)` with the session the call went through (x-ui: `IXuiHttpClientProvider.ReportTransportFailure`) and let the next call reconnect; a late report of an old generation never closes a newer session. Never dispose or rebuild the pooled session yourself, and never retry a client write blindly (Docs/25 §4.5). |
| Open a User Manager API connection | Take the per-server token first — `using var token = await synchronization.GetToken(radius.Name);` before `ITik4NetHandler.ConnectTo`, as every method of `SessionRadiusSyncUserManagerService` does. A second connection through the same forward stalls while the first is still reading and the 15 s open timeout then drops the tunnel out from under that read (Docs/27 R3). |
| Filter User Manager sessions by date | Through the API keep the ISO `s` literal (`index.AddSeconds(-1).ToString("s")` → `?>started=2026-11-22T13:01:41`): RouterOS evaluates it correctly. In the console `where` use a quoted space literal (`"2026-11-29 07:01:41"`) or a time-typed variable — an unquoted `T` literal is typed as a string and the comparison matches every row (Docs/27 F1). Never "fix" the API literal to the console format. **Version note (Docs/27 F5): on RouterOS 7.20.6 — the test VMs — the API date filter selects nothing while the console's quoted literal works; the API literal was verified on VM04 (7.21.4) only.** |
| Seed User Manager sessions in a test | No PPP client: the fake NAS (`Backend/Tests/Initializer/FakeNas*.cs`, Docs/27 §9) sends RADIUS accounting from the host — `FakeNasRouter` enables UM and adds the `it-nas` router entry, `FakeNasSessions` plants closed/open rows. Accounting-Requests carry **no** `Message-Authenticator` (RouterOS drops them), Access-Requests must carry one. Clean up in `finally` **before** removing the users and by `nas-ip-address` (`FakeNasProbe.CleanupAsync`): `OutSourceLauncher` restores a VM once per run, so a leftover reaches the next test of the same run. |

---

## Index

Full reading order and per-file purpose is in [Docs/00-index.md](Docs/00-index.md). Quick map:

- [Docs/01-overview.md](Docs/01-overview.md) — product overview, external resources, phases
- [Docs/02-architecture.md](Docs/02-architecture.md) — projects, dependencies, DI composition
- [Docs/03-domain.md](Docs/03-domain.md) — entities, enums, business rules
- [Docs/04-application.md](Docs/04-application.md) — application services and `JobInterval`
- [Docs/05-infrastructure.md](Docs/05-infrastructure.md) — repositories, Dapper, Roslyn pricing
- [Docs/06-radius-integration.md](Docs/06-radius-integration.md) — dual-Radius dispatch
- [Docs/07-server-bridge.md](Docs/07-server-bridge.md) — SSH/Process/Script engine
- [Docs/08-portal-api.md](Docs/08-portal-api.md) — REST API surface (all endpoints)
- [Docs/09-database.md](Docs/09-database.md) — MSSQL schema + `TotalPlanState` view + Radius DB
- [Docs/10-frontend.md](Docs/10-frontend.md) — Angular app summary
- [Docs/11-business-flows.md](Docs/11-business-flows.md) — end-to-end scenarios
- [Docs/12-current-state.md](Docs/12-current-state.md) — implemented vs stub, starting points
- [Docs/13-xray-integration.md](Docs/13-xray-integration.md) — x-ui data-plane integration plan (adapter replacement, traffic model)
- [Docs/14-defects-audit.md](Docs/14-defects-audit.md) — prioritized defect/security/performance audit of issues **not** in `Architecture/TODO.md` (fix tracking lives there)
- [Docs/15-payment-p2.md](Docs/15-payment-p2.md) — P2 payment design: card-to-card + receipt + wallet (decisions, data model, API contract) + the **receipt-review phase** (IDEAS 6): decision record D1–D13, the counted-row rule (note 4), the two-phase debt cascade (`IDebtCascadeService`: revokes the newest purchases on a rejection and blocks their accounts, restores them oldest-first on real money), the admin receipt queue API, edge cases and open items — **implemented 2026-12-01 (D11 scope confirmed 2026-12-01: the purchase gate applies to every user below the threshold)**
- [Docs/16-multi-server-panel.md](Docs/16-multi-server-panel.md) — multi-server admin panel decision record: FreeRadius→RadiusDesk rename, x-ui dispatch/identity/UUID-rotation decisions, open items + probe checklist
- [Docs/17-xui-traffic.md](Docs/17-xui-traffic.md) — x-ui traffic model & enforcement decision record (D5–D14): delta-row TrafficData, Renewal-hosted anchor/decision columns, server-side enforcement, collector + probe matrix
- [Docs/18-test-coverage.md](Docs/18-test-coverage.md) — test coverage governance: coverage commands, measured baseline, requirement→test traceability matrix, known gaps (replaces the deleted `TestPlan.md`)
- [Docs/19-deploy-runbook.md](Docs/19-deploy-runbook.md) — first-release Plesk deploy runbook: fresh production secrets, `private/secrets.json` loader + startup guard, DB install from scratch, manual FTP publish and verification
- [Docs/20-admin-panel-roles.md](Docs/20-admin-panel-roles.md) — admin-panel roles decision record: D1–D13 (Role/UserTypes.AllowSelfService, payer=actor, admin wallet ledger), access matrix, 6-phase roadmap; **§8 D7–D14**: server configs as files (`<id>.config`/`<id>.key`, `ServerConfigOptions:Path`, the one-time legacy-column sweep, repository hydration), the masked config modal (`GET config` / `set-config` / `set-ssh-key`), and the key-never-inside-the-config rule
- [Docs/21-social-media-telegram-channel.md](Docs/21-social-media-telegram-channel.md) — telegram channel record (D1–D6): channel-neutral `ISocialMediaService` + runtime channel selection, one-time-code chat binding, Telegram-first reset/warnings with email fallback
- [Docs/22-panel-user-vpn-split.md](Docs/22-panel-user-vpn-split.md) — panel-user/VPN-account split record (D1–D14): `PanelUser` + `VpnAccount` entities, N accounts per user, D3 username rule, realm choice at purchase + stale migration, per-account status axes, `accountId` API contract
- [Docs/23-xui-local-test-vm.md](Docs/23-xui-local-test-vm.md) — test-isolation record (D1–D5): no test ever touches live servers, no references to the upstream production-infrastructure repo, the only sanctioned x-ui integration target is a local VirtualBox test panel; includes the ready work order
- [Docs/24-server-capacity-realm-title.md](Docs/24-server-capacity-realm-title.md) — byte-based server capacity & customer-facing realm title record (D1–D9): `Server.CapacityBytes` in bytes (GB only in the admin form), `Realm.Title` for customers while `Realm.Name` stays the system identifier, sanitized OpenVPN `FRIENDLY_NAME`, display matrix, open items found while registering the first servers; **D8 (IDEAS 5)**: the unit rule — fixed GB in input forms, the largest fitting unit through `printCapacity`/`printTraffic` in every list/tooltip/report; **D9**: a plan with unlimited connections has no rate bound — its quota or the unmetered default decides its demand
- [Docs/25-server-channel.md](Docs/25-server-channel.md) — server-channel decision record + implementation spec (D1–D12): one SSH session per server with an ed25519 key and a pinned host key; x-ui's HTTP API and MikroTik's API ride it through a loopback port-forward; per-server `Transport` (`Direct | SshTunnel`), SSH session pool, validation, admin connection test, server-side prerequisites, test plan, rollout order; the first-publish host checks (D11) were answered on the host and removed (D12); §2.1 where the implementation differs from the first draft; appendix A the proof program, appendix B its report on the infrastructure owner's production hosts — **implemented in code (2026-11-26); the VM-tier integration tests passed on the local fixtures (2026-11-27); first publish 2026-11-29 answered G1/G2 on the host (D12); still open: the idle-hour worker-lifetime observation (Docs/19 §4)**
- [Docs/26-admin-renewal-payer-exception.md](Docs/26-admin-renewal-payer-exception.md) — admin-renewal payer exception spec: actor vs payer separation, owner-based payer choice, negative wallet balance for admin operations, `ActorId` audit, acceptance scenarios
- [Docs/27-user-manager-session-sync.md](Docs/27-user-manager-session-sync.md) — User Manager incident + decision record (2026-11-29): why `current-con-state` failed (400/500) or took 35–60 s and why the hourly `JobInterval` spends ~75 s in `UpdateTrafficData` on VM04 (155k-row session table scanned server-side, sync window reaching back to the oldest open session, per-server token); verified RouterOS facts (ISO `T` literal works in the API but not in the console; usage counters are separate from sessions); decisions (keep the API literal, nightly deletion of closed sessions + `optimize-db` on the router) and the ordered implementation plan for the next session — **the 2026-11-29 sessions changed no production code; §11 below did**; **§9–§10 (same day, second session): measured on the test VM with a fake RADIUS NAS in test code (`FakeNas`) — User Manager builds a session from an Accounting-Start alone, so session tests need no PPP client; the cleanup script works (10k rows in 3.8 s, `user monitor` unchanged); on RouterOS 7.20.6 the API date filter selects nothing while the console's quoted literal works (version-dependent — re-check on VM04 before step 3 relies on it); the second-connection stall of §1 does not reproduce on the test VM in nine variants**; **§11 (2026-11-30): dashboard reads wait at most 5 seconds for the per-server token, the hourly read waits without that cap, mutations take no token, `JobInterval` starts 5 minutes late and survives a failed `UpdateTrafficData`, and a mock test pins the API date literal; the nightly router cleanup is scheduled on VM04 (§6 step 1 — first run 2026-12-01 04:00, deletion and vacuum not yet observed) — the connection-state cache and the sync-window query remain open**
- [Docs/28-pricing-groups.md](Docs/28-pricing-groups.md) / [Docs/29-pricing-plans.md](Docs/29-pricing-plans.md) / [Docs/30-idea-1-execution.md](Docs/30-idea-1-execution.md) — idea 1 (pricing groups + plan quotes): see the Known gaps entry below
- [Docs/31-account-switcher-statuses-revival.md](Docs/31-account-switcher-statuses-revival.md) — account switcher record (D1–D6): every account listed with every status, the derived «اتمام پلن» badge, revival renewal for `Deactivated` (amends Docs/22 D12), the access area keeping Deactivated ids reachable, the dashboard limited view
- [Docs/32-error-management.md](Docs/32-error-management.md) — error-message management record (D1–D4): the two-level error model (`UserException` business errors vs system 500 + fixed message), both response transports serialize identically camelCase (the middleware resolves MVC `JsonOptions`, so business messages from the exception path finally display), the log level follows the exception class, the dev-only `Developer` body field, dead `MessageMethod` removed from the backend contract and the friendly frontend 429 text — implemented 2026-12-04
- [Docs/33-pricing-plan-admin-crud.md](Docs/33-pricing-plan-admin-crud.md) — pricing-plan admin CRUD record (D1–D9): the `/plans` page + `/api/pricing-plan`, save-time script validation through `ValidateScript` (uncached — the per-plan calculator and its restart rule are untouched), **no** single-active-per-group guard (multiple active plans storable — the Docs/34 picker takes the choice), name/group create-only, delete guards (website plan / `AnyInvoice` since `Invoice.PlanId` has no FK / realm rows cleared in-transaction), traffic GB form-only
- [Docs/34-renewal-plan-picker.md](Docs/34-renewal-plan-picker.md) — renewal plan/realm picker record (D1–D10) + the flow-audit fixes: `GET /api/plan/plans` with axis bounds (null pair = open axis), the `ChoiceCardsComponent` picker (stale: realm → plan; normal renew: plan only; first purchase: realm → plan), plan-driven axis menus (multiples of the base, disabled open axes showing the computed value), estimate priced exactly like the purchase (realm, state, account-less branch, issue-time selectability), the wallet-settled invoice ending `Completed`, the top-up no longer canceling a pending purchase, and the debt line on a payable above the total — **implemented 2026-12-04; open: receipt-amount reconciliation, pending-invoice expiry**
- [Docs/35-money-unit-standard.md](Docs/35-money-unit-standard.md) — money unit standard record (D1–D8): Toman as the only storage/wire unit (no data migration — the financial tables were empty), every display 1:1 through `printMoney`, the single converted surface (admin users-list balance ÷1000 `printHezarToman` + unit label), Toman inputs, the Toman calculator formula + one-time guarded script refresh (the SQL seed is gone — the plan is created manually), the 5M top-up cap with INT columns and sums kept — **implemented 2026-12-04; open: retiring the guarded script-refresh block after one release**
- [Docs/36-renewal-axis-ui.md](Docs/36-renewal-axis-ui.md) — renewal axis button rows + the bandwidth axis (D1–D6): the form's axis pickers became the shared `AxisButtonsComponent` (contiguous colored ribbon for time/traffic, evenly spread buttons for users/bandwidth, single row with horizontal scroll), open axes keep the Docs/34 D9 strip while an open bandwidth row is hidden entirely, the fourth axis sends Mbps integers seeded from `PlanInfoModel.Bandwidth`, the choice-card overflow fix and the sidebar-family tint — **implemented 2026-12-05; open: nothing of its own (the Docs/34 remainder stays)**
- [Docs/37-combined-bandwidth-burst.md](Docs/37-combined-bandwidth-burst.md) — combined bandwidth (burst) record (D1–D10): the burst decided only by the calculator (`required BandwidthBurst`, no `PricingPlan` column, no picker input), the base/burst pair through the invoice snapshot (`QuoteBandwidthBurst`) and `Renewal.RateLimitBurstInMeg` into every view and overview, the User Manager limitation `limit-speed-{base}M-{burst}M` (threshold = base, time = 20s, symmetric rx=tx), the per-server config write lock (`user-manager-config:{id}` — never the session-sync read token), the removed 25-multiple/whole-GB checks with byte-based limitation/profile names, the pre-burst refresh guard, and the Simorgh seed values (monthly 4/8) — **implemented 2026-12-05; open: the customer form (Docs/36) picks the base and does not show the burst, and the guarded refresh blocks retire after one release together with Docs/35's**
- [Docs/38-coreui-ui-unification.md](Docs/38-coreui-ui-unification.md) — CoreUI theme unification (TODO.md:16, D1–D9): audit of the 28 templates (four text-field patterns, the no-op `cText`, dead `bg-light-*`, hex outside the theme, `getColor`×7, table chrome drift), canonical patterns per context (auth icon-prepend / admin modal `cLabel`+`cFormControl` / input-group only for units, prefix-suffix and actions), the color rule (hex only in `_theme.scss` + brand), more free components (`c-callout` hints, `btn-check` mode toggles, `form-switch` booleans, breadcrumb, progress) — **decision + 11-phase plan registered 2026-12-05; each session runs one phase and records the result in §5 of the doc; open: all phases (phase 10 closes the TODO row)**

---

## Known gaps / starting points

The platform is functional for the customer-facing flow (auth, account, plan renewal + card-to-card receipt billing, dual-Radius + x-ui sync, background jobs, email notifications, the Telegram social channel — runtime-selected, see [Docs/21-social-media-telegram-channel.md](Docs/21-social-media-telegram-channel.md), dynamic pricing, main frontend pages, and the role-based management panel on the single Portal host — see [Docs/20-admin-panel-roles.md](Docs/20-admin-panel-roles.md), and the panel-user/VPN-account split with multi-account purchase — see [Docs/22-panel-user-vpn-split.md](Docs/22-panel-user-vpn-split.md)). Incomplete areas:

- **`Backend/Admin` host** — deliberately set aside (Docs/20 D7: one Portal host + one Angular app); it stays an empty skeleton (`Program.cs` + empty `AddAdminServices`). The management panel itself is built and lives in Portal (`/api/user/*`, `/api/server/*`, `/api/wallet/*` + frontend `/users`, `/servers`, `/wallet`).
- **`SetOVpnCertificate`** (`MikrotikRadius/Application/MikrotikDirectService.cs:165`) — throws `NotImplementedException` (deferred to the OpenVPN support phase; gated behind the `ServerFeature.Ovpn` bit).
- **WhatsApp** — future adapter on the channel-neutral `ISocialMediaService` (one class + one keyed registration in `OutSource/ServiceFactory.cs`; `SocialChannel.WhatsApp` is reserved). No compile-time gates anymore.
- **x-ui integration tests (local test VM)** — implemented (2026-11-21/22; [Docs/23](Docs/23-xui-local-test-vm.md) D4 + §4 item 4, run history in [Docs/18](Docs/18-test-coverage.md)): `XuiPanelInitializer` mirrors `MikrotikInitializer` (poweroff → restore `clean-test-state` snapshot → headless start → HTTP-login readiness), and the `XuiPanel*Test` tier in `Backend/Tests/Facts/Xui/` binds the real `XuiApiService` to the local VirtualBox x-ui panel — transport, client lifecycle + UUID rotation, online clients, traffic sync (delta/epoch/rotation) and a real VLESS data plane (`VlessWsClient`). All classes are tagged `Prerequisite=Vm` and serialized in `XuiPanelTestCollection` (x-ui writes its inbound settings through an unlocked read-modify-write). Green runs: 20 tests twice (2026-11-21), the whole `Facts.Xui` layer 83/83 including the data plane (2026-11-22); the tunnel tier `XuiPanelTunnelTest` is part of the server-channel work (Docs/25, green 2026-11-27). The mock tier (`XuiApiMoq` / scripted transport) stays as the fast contract layer, the VM comes from `Scripts/xui-test-vm.sh`, and per Docs/23 no test ever touches a live server. Nothing of its own remains open.
- **Google Auth** — listed as phase 5 in `README.md`.
- **Server channel (SSH key + tunnel)** — implemented for the `SshTunnel` transport ([Docs/25-server-channel.md](Docs/25-server-channel.md)): one pooled SSH session per server with an ed25519 key and a pinned host key, x-ui and User Manager traffic through a loopback port-forward, and the admin connection test (`POST /api/server/test-connection`), which shows the outbound TCP and the loopback bind for each server row. Rows without `Transport` keep the direct, password-based path. The local VM tests (`XuiPanelTunnelTest`, `MikrotikTunnelTest`) and the RouterOS error-channel observation are in (2026-11-27; fixture via `provision`/`refresh` on the test-VM scripts). First published 2026-11-29: the host answered the first-publish checks and they were removed (Docs/25 D12). Still open: a real PPP session (it does not come up on the single test router — first real use) and the idle-hour worker-lifetime observation (Docs/19 §4, Docs/25 D12).
- **User Manager session sync (VM04)** — decision record [Docs/27](Docs/27-user-manager-session-sync.md). Shipped 2026-11-30 (§11): dashboard reads wait at most 5 seconds for the per-server token and then return `UserException`; the hourly `GetTrafficData` waits without that cap; mutations (including `ChangeVpnPassword` and `SweepDeactivateUsers`) do not take the token; `JobInterval` first fires 5 minutes after process start and a failed `UpdateTrafficData` is logged while the rest of the hour continues; a mock test pins the `>started` literal. The nightly deletion of closed sessions + `optimize-db` is scheduled on VM04 since 2026-11-30 (Docs/27 §6 step 1; first run 2026-12-01 04:00 — the deletion and the vacuum on 7.21.4 are not yet observed). Still open: the short `GetActiveConnections` cache; replacing the `started`/`MinOpenStart` window with `active=yes` + `ended > watermark` (billing-critical — **on RouterOS 7.20.6 the API date filter returns 0 rows while it works on VM04's 7.21.4**, so verify it read-only on VM04 first). The `BufferedStream` experiment was dropped. The second-connection stall of Docs/27 §1 did not reproduce on the test VM (Docs/27 §10); it stays a VM04-specific open item, and writes now open that second connection while a read holds the token.
- **Server config legacy column (Docs/20 D11)** — `Server.Config` (`ServerEntity.JsonConfig`), `ServerConfigProtection` + its Data Protection wiring and the `{app}/data-protection-keys` folder stay for **one release** only: the startup sweep (`LegacyServerConfigMigration`) moves every remaining column value to `<id>.config`/`<id>.key` and clears it, and nothing writes the column anymore. Remove the column, the protection bridge, the wiring and the `ConfigMaxLength`-era docs (Docs/08 server table, Docs/14 M12) together in the next release once every deployment has started once on this one (TODO 7 in `Architecture/TODO.md`).
- **Link builder address source** — `VlessLinkService` builds `tcp/ws/grpc/xhttp` + `none/tls/reality` links, resolving REALITY link material from the flat client-style keys and from the panel's own shape (`realitySettings.settings`, `serverNames`, `shortIds`; Docs/24 §5.2). Still open: the link address is the server row's `DomainName`/`IpAddress` plus the inbound port (Docs/16 D4) and the inbound's `externalProxy` is not read.
- **Receipt review + debt cascade (IDEAS 6)** — implemented 2026-12-01 ([Docs/15](Docs/15-payment-p2.md) review-phase section): the admin queue `/receipts`, `approve-receipt`/`reject-receipt`, `IDebtCascadeService` (purchase debits `Rejected`, VPN accounts `Blocked`, restore oldest-first on real money), the counted-row rule (note 4) and the D11 purchase gate. **D11 scope is confirmed (2026-12-01):** the gate applies to every user below the threshold, not only to users with a rejected purchase. Edge: a `Deactivated` account whose purchase was rejected while the panel user was deactivated is not re-activated by the cascade (only `Blocked → Active`) — after the debt is settled it opens through panel reactivation or `set-account-status = Active`.
- **Pricing groups & plan quotes (IDEAS 1)** — implemented on the `pricing-policy` branch ([Docs/28](Docs/28-pricing-groups.md), [Docs/29](Docs/29-pricing-plans.md), execution record [Docs/30](Docs/30-idea-1-execution.md)): `UserGroup` thresholds, `PricingPlan` + typed calculator, the quote snapshot on the invoice, the routing-only action, and the admin on-behalf renewal paid from the target's wallet. **Plan selection (slice 2) landed 2026-12-04** ([Docs/34](Docs/34-renewal-plan-picker.md)): `GET /api/plan/plans` + the card picker in the renewal form (realm → plan for stale/first purchase, plan only for a normal renewal) + plan-driven axis menus, plus the flow fixes (wallet-settled invoice `Completed`, top-up keeps a pending purchase alive, the debt line). **Admin plan CRUD is implemented 2026-12-04** ([Docs/33](Docs/33-pricing-plan-admin-crud.md)): the `/plans` page + `/api/pricing-plan` (`list`/`save`/`delete`), save-time script validation through `IPriceCalculator.ValidateScript` (an uncached one-off compile — never validate through `GetCalculator`, which returns the plan's *live* script and logs a bogus change warning), name/group create-only, delete guards (website plan / `AnyInvoice` / realm rows cleared in-transaction), and — same day, D10 — the **calculator tester** in the plan editor (`POST /api/pricing-plan/test` via `IPriceCalculator.TestScript`): the draft script of the textarea runs uncached with the admin's input and returns the full `PlanQuote` under the purchase-path contract, closing the root-`TODO.md` price-verification item. **The bandwidth axis UI is implemented 2026-12-05** ([Docs/36](Docs/36-renewal-axis-ui.md)): the axis rows of the renewal form became the shared `AxisButtonsComponent` (colored ribbon for time/traffic, evenly spread buttons for users/bandwidth, horizontal scroll when the options overflow) and the fourth axis sends its picked Mbps value — a bandwidth-bound plan is purchasable from the form; the open-axis rule stays Docs/34 D9 except that an open bandwidth row is hidden entirely. **Open — slice 3 remainder:** an admin pays a target's invoice by receipt, which goes to the normal review queue; auto-approval and the pure-zero gift are not implemented. **One release only:** `RequiredSettingsGuard.RetiredKeyWarnings` names a left-behind `ManagementOptions:WalletDeactivationThreshold` in the boot log — remove it with the next release (`Architecture/TODO.md`).
- **Retired configuration key (Docs/28 D4)** — `ManagementOptions:WalletDeactivationThreshold` no longer exists; the threshold lives on `UserGroup.Threshold`. A value left in `private/secrets.json` is ignored and reported once at boot.
- **Account switcher: all accounts + statuses + revival (Docs/31)** — implemented 2026-12-03 ([Docs/31](Docs/31-account-switcher-statuses-revival.md)): the switcher, `get-user` and `full-info` list every VPN account (Deactivated included — one `GetAccountsOverview` read + `UserVpnAccountModel.Of` carrying `planExhausted`); the header menu and the users-management rows render the status badges including the derived fifth state «اتمام پلن»; renewing a Deactivated account revives it (settlement CAS `Deactivated→Active` + re-provision — amends Docs/22 D12's "terminal"); the access area keeps Deactivated account ids reachable; the dashboard shows its limited view for any non-Active selection. Suspended/Blocked renewal refusals and the service-operation refusals for Deactivated accounts are unchanged.

- **Combined bandwidth burst (idea 10)** — implemented 2026-12-05 ([Docs/37](Docs/37-combined-bandwidth-burst.md)): the burst lives only in the calculator (`PlanQuote.BandwidthBurst` + `EnsureValid`), travels through the invoice snapshot (`QuoteBandwidthBurst`) and `Renewal.RateLimitBurstInMeg` into the views and overviews, and the User Manager adapter builds `limit-speed-{base}M-{burst}M` (threshold = base, time = 20s) behind the per-server `user-manager-config:{id}` write lock. Fixed with it: the 25-multiple/whole-GB adapter checks (byte-based `limit-traffic-{bytes}B`/`profile-{bytes}B` names — the seeded 40G traffic plans were unsettleable) and the 2M rate hardcode; `PricingPlanRepositoryTest.QuotePath` was rebuilt (its pre-existing red: the seed claims landed in 99dfbb8, the seed was removed in 0cdfb4d and the Mssql tier never re-ran). The plans tester shows the burst row; the customer form (Docs/36) picks the base and does not show the burst. The Simorgh seeds (separate repo) get monthly 4/8 in the same release window.
- **CoreUI theme unification (TODO.md:16)** — decision + 11-phase execution plan registered 2026-12-05 ([Docs/38](Docs/38-coreui-ui-unification.md)), nothing executed yet: the audit (four text-field patterns, the no-op `cText` on the renewal username, dead `bg-light-*`, hex outside the theme, `getColor`×7, table chrome drift) and the canonical patterns (auth icon-prepend, admin modal `cLabel`+`cFormControl`, input-group reserved for units/prefix-suffix/actions, the color rule, `c-callout`/`btn-check`/`form-switch`) are recorded in Docs/38 D1–D9. Each session runs exactly one phase (1–9 ordered, 11 optional before 10, 10 always last and closes the TODO row) and records its result in Docs/38 §5.

See [Docs/12-current-state.md](Docs/12-current-state.md) for the full list and where to start for each, and `Architecture/TODO.md` for the original backlog.
