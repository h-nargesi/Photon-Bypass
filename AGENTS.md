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
    Root --> Archive["Archive/ (frozen legacy notes)"]
    Root --> Design["Design/ (page mockups)"]
    Root --> Docs["Docs/ (generated agent docs)"]
    Root --> Scripts["Scripts/ (deploy tooling)"]
```

| Path | Role |
|---|---|
| `Backend/Photon-Bypass.sln` | .NET 8 solution, the application core |
| `Frontend/` | Angular SPA (CoreUI 5 + Angular Material + Chart.js) |
| `Database/LocalDatabase/` | MSSQL schema + seed + key view (`TotalPlanState.sql`) |
| `Archive/` | Frozen legacy notes (the former Architecture folder): `structure.md`, `analyse.md`, the original `TODO.md` (open items moved to the root `TODO.md`), `todo-done.md` — provenance only |
| `Design/` | Page mockup images |
| `Docs/` | **This documentation set** (generated, agent-focused) |
| `Scripts/` | First-release deploy script (`deploy.sh`: ordered DB install + `DeployCli` admin bootstrap); logs under `Scripts/logs/` (gitignored) |

> Note: `Backend/Administration/` exists on disk but is **not** part of the solution (orphan folder, empty controllers). `Backend/Tik4net/` holds the vendored `tik4net` library (solution folder `Tik4net`), not `ThirdParty/`; `Tik4net/tik4net.tests` (the upstream MSTest integration tests — they compile against MSTest and need the live router of their `App.config`) is likewise an orphan folder kept out of the solution, so the solution build stays green.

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
dotnet test Backend/Photon-Bypass.sln        # xUnit + Moq + FluentAssertions (use DOTNET_USE_POLLING_FILE_WATCHER=true for a full run on this host — Docs/18 §3)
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
- **Size is a symptom, not a verdict.** An oversized *production* class or file is a reason to ask a design question, not proof of a flaw — long test fixtures, vendored code (`Backend/Tik4net/`), mappers and cohesive CRUD facades are long and healthy. The question is cohesion: does the unit carry more than one responsibility (quoting, issuing, settling, gating and reporting in one class is a flaw — extract by responsibility, never by line count or `partial`), or one responsibility that is simply long? Judge by what changes together and what one change forces you to read. A method of a few hundred lines is the stronger smell.
- **Fix it gradually, at the touch point.** When a task enters an oversized unit, leave the part it touched better than it was: extract that responsibility (a gate, a helper, one step of a long method) into a named unit inside the same layer — never a rewrite, never a split by size. Behavior-preserving, so a refactor is its own themed commit with no functional change in it; verified by the tests you can actually run (code covered only by the VM tier is refactored only when that tier can run); and bounded by the task — an extraction bigger than the task becomes a Persian item in `TODO.md`, not a detour.
- **Commit granularity**: land a feature as small, themed commits (schema/entity → application → API/frontend → tests/docs). A one-shot landing of dozens of files makes review expensive and defect-prone — the idea-1 branch needed a whole second review session for 20 findings (Docs/30 §«بازبینی»).
- **Documentation-first as the positive pattern**: record design decisions in a numbered `Docs/` decision record before or with the code, and update `AGENTS.md` plus every affected `Docs/` file in the same change. Docs/28–30 of idea 1 are the model to repeat — the docs of a change are part of the change, not an afterthought.

**استاندارد کیفیت (الزامی)**: تحلیل، طراحی و کدنویسی باید کاملاً حرفه‌ای انجام شود؛ اصول design pattern و clean code به‌درستی رعایت شوند؛ به نکات پرفورمنسی و مقیاس‌پذیری دقت شود؛ و پروژه طوری پیش برود که نگهداری و توسعه‌ی بعدی بدون اشکال و با کمترین هزینه ممکن باشد.

**دو قاعده‌ی فرایندی (الزامی)**: قابلیت با کامیت‌های خرد و موضوعی land شود، نه یک‌جای ده‌ها فایل (هزینهٔ بازبینی؛ نشانه: جلسهٔ بازبینی دوم ایده ۱ با ۲۰ ایراد). و مستندسازی قبل/هم‌زمان با کد در `Docs/` (سند تصمیم شماره‌دار) ثبت و در همان تغییر به‌روز شود — الگوی Docs/28–30.

**دو قاعده‌ی ساختار کد (الزامی)**: حجم زیادِ یک واحدِ کدِ محصول نشانه است نه حکم — پرسشِ انسجام مطرح می‌شود (چند مسئولیت در یک کلاس = اشکال، یک مسئولیتِ طولانی = سالم) — و اصلاح در همان نقطه‌ی لمس و به‌مرور انجام می‌شود: استخراجِ مسئولیت، بدون تغییر رفتار، در کامیت جداگانه و در محدوده‌ی همان تسک؛ بزرگ‌تر از آن، یک قلمِ فارسی در «TODO.md» می‌شود.

---

## Documentation language (mandatory)

- **Language follows the author.** Agent-authored documents — `AGENTS.md`, everything under `Docs/`, and the technical READMEs beside the code (`Database/LocalDatabase/README.md`) — are written in **English** (title and body; one one-line Persian summary per section/doc is the sanctioned exception for the human reader). User-authored documents — `TODO.md`, `IDEAS.md`, the root `README.md` and the legacy notes under `Archive/` — are **Persian** and are never translated by the agent; anything the agent appends there (completion notes, status annotations) is Persian too.
- **Conformance is gradual, never a translation pass.** Text you write or rewrite goes in the document's target language; existing non-conforming text (a Persian body in `Docs/`, a Persian line that starts with a Latin word) is converted only when that passage is being rewritten anyway. A mixed-language file during the transition is expected. Historical decision records keep their `> **English summary**` blockquote as the agent's reading surface; a new English doc adds no summary block.
- **A Persian line starts with a Persian word.** A Latin token (`Docs/43`, `Renewal`, `set-prefix`, a URL) may appear *inside* the sentence, never as its first word — otherwise the bidi paragraph renders left-anchored and unreadable. Put the label after a Persian lead («اصلاح C1: …») or on its own line. Markdown list markers, checkbox states, and digits are neutral.
- **`Archive/` is frozen history.** Read it for provenance only; never treat a checklist there as a backlog. The only live backlog is the root `TODO.md`.
- **Doc numbers are unique and permanent.** One number per file, never reused; a number left empty (by a deleted doc, or never used — 41 and 45) stays empty: skip over it, never backfill. **Numbers may collide on a branch merge** (this is how 40 and 43 collided): before finishing a merge, run `ls Docs/` and fix any collision in the merge itself — the incoming doc moves to the next free number and every citation of it (docs, code comments, spec names) is re-pointed. The next new doc takes `max + 1`. Cite a doc by its number where that number is unique; a full slug (`Docs/43-on-demand-traffic-sync`) is always acceptable.

**قاعده‌ی زبان اسناد (الزامی)**: اسنادِ agent — «AGENTS.md»، «Docs/» و READMEهای فنی کنار کد — انگلیسی؛ اسنادِ کاربر — «TODO.md»، «IDEAS.md»، «README.md» و یادداشت‌های legacy — فارسی و بدون ترجمه؛ هر خط فارسی با کلمه‌ی فارسی شروع شود تا راست‌چین و خوانا بماند.

---

## Conventions for safe edits

| If you want to… | Do this |
|---|---|
| Register a new service | Add it to the matching project's `ServiceFactory.cs`. Use `AddLazy*` from `Shared/Tools/LazyDependencyInjections.cs`. |
| Add a Repository | Implement `IEditableRepository<T>` on `DapperRepository<T>` base; register `AddLazyTransient<IRepo, Repo>()` in `Infrastructure/ServiceFactory.cs`. Map entity with `[Table]`/`[Key]`. |
| Reference a panel user from an entity or parameter | Name it `UserId` (as in `VpnAccount.UserId`, `Wallet.UserId`). "Account" always means a VPN account (`VpnAccountId`, the `accountId` API param) — never name a panel-user reference `AccountId`. |
| Gate a panel-user capability, or pick the payer of an on-behalf purchase | The ordered ladder `PanelUser.[Type]` is the single source (Docs/40): `Dependent < Customer < AccountCreator < Manager < Admin`, gated only through `type.AtLeast(...)` — never raw comparisons and never a client-side re-implementation (the models carry the derived `canRenew`/`canCreateAccount` booleans). `Owner != NULL` forces `Dependent` (the DB CHECK `CK_PanelUser_Type_Owner` and the application agree); an ownerless dependent is legal. The on-behalf payer comes from `PlanApplication.PayingUser`: a dependent **with** a manager pays from that manager's wallet, every other target from its own — and the financial gates (D11 floor, money-need, threshold cascade) run on that resolved payer. `NewAccount` and the first-purchase estimate additionally need the **actor** at `AccountCreator` or above — then the `AllowNewAccount` freeze (an admin actor is exempt) and the owner's `AccountPrefix` (Docs/42). |
| Base, set or clear a VPN username's prefix | The namespace root is `PanelUser.AccountPrefix` (Docs/42): a new VPN username = prefix + suffix (the old D3 rule with the panel username as base is amended), register/Create/AdminSeeder default a new user to the panel username, and NULL (an existing row left unset, or the admin's deliberate clear) freezes new-account issuance for that user (the friendly «برای ساخت اکانت جدید…» refusal). Only the admin runs `set-prefix` (self/admin-target refused; friendly 409 via `IPanelUserRepository.IsPrefixTaken`, the filtered unique index `UK_PanelUser_AccountPrefix` closes the race); 3..18 chars, letter-start, username charset. The `ManagementOptions:AllowNewAccount` key (off by default, mirrored to the public app-config) freezes issuance for every non-admin actor while renewals, top-ups and settlements stay open; the settlement of an issued invoice re-checks only the username's shape and uniqueness — never its base. The wire keeps full usernames: `suggest-username`/`new-account` send them whole and the renewal form renders the prefix as the input-group prepend with a suffix-only input, composing `prefix + suffix` back on submit. **Docs/44: the same form buys on behalf of a foreign target** — the UI gate is the derived `isManager` flag (admin included) + the admin's freeze exemption, the prepend and the suggestion base are the **target's** prefix (`TargetModel.AccountPrefix` rides login/get-user; `suggest-username?target=`), a prefix-less target shows the actionable `c-callout` hint, and `plans`/`estimate`/`new-account` carry `target` while the payer follows the Docs/40 matrix unchanged. |
| Show a realm to a customer | Render `RealmEntity.DisplayTitle` (`RealmChoiceModel.Title`, `RealmTitle` on account rows). `Realm.Name` is the ≤ 15-char system identifier and stays on admin views, alarms and logs (Docs/24 D5–D7). |
| Set a server capacity, or seed a server through raw SQL | `Server.CapacityBytes` is bytes, `1 .. 1 PiB`; only the admin form takes GB (`1024³`) and converts. In raw SQL the `Config` JSON keys must be PascalCase (`SshConfig`, `WebApiConfig`, `Ssl`, …): the parser is case-sensitive and silently ignores camelCase (Docs/09). |
| Need an account's current plan state | The **timeline engine** owns it (Docs/50, phase 5): `IAccountEntitlementService.EvaluateAccount(account_id)` → `TimelineEvaluation` — the current grant (its own remaining, start/end), the queue summary, the tail. Per-request readers (dashboard, credential/connection gates, staleness, purchase guards) evaluate fresh; bulk readers (monitoring, capacity, the account list) read the materialized `AccountEntitlement` rows (the hourly materializer in `JobInterval`, `Version`++ only on change). A sequential grant's usage is the account's cumulative usage minus `Renewal.UsageAtStart` (stamped when the grant starts); the legacy head keeps its stacked mapping. The settlement writes no merged projection any more (retired 2026-12-26): `ExpirationDate` on a sequential row is only a pending first-auth grant's deadline (the real expiry once activated), and `CumulativeTrafficLeft` is not written; never stack anything yourself. `RenewalId` (NULL = no renewal) remains the only "has a plan" signal on the view; `Renewal.State` NULL = the legacy cohort (the last NULL row of an account is its head with the stacked limits, earlier NULL rows are consumed). |
| Touch a wallet balance or a receipt | The counted-balance rule lives in one SQL fragment, `WalletRepository.CountedRowSql` (mirrored in `WalletRepositoryMoq.CountedBalance`): `Completed`/`Rejected` rows always count, a `Verifying` row counts only while the user has no rejected purchase (Docs/15 review phase, note 4). Every balance consumer goes through `IWalletRepository.GetBalance` — never re-sum wallet rows elsewhere; the debt cascade's shortfall uses the strict balance (`include_verifying: false`). List columns with balances use the batch `IWalletRepository.GetBalances(ids)` — admin user list, receipts queue — never a wallet join elsewhere (the user list reads it for admins only; managers get no `balance` key at all — `WhenWritingNull`). **No invoice read selects the receipt blob/text (`VARBINARY(MAX)` — Docs/15 D8): ordinary reads use the explicit `InvoiceRepository.ReadColumns` list, `InvoiceEntity.HasReceipt` derives from `ReceiptAt`, and only `GetReceiptImage` (the admin `receipt-image` endpoint) loads the bytes.** `BalanceStatus.Rejected` goes **only** on purchase debit rows. Review endpoints (`approve-receipt`/`reject-receipt`) and `WalletApplication.Adjust` call `IDebtCascadeService`: repo steps inside the caller's open transaction, radius sync + History through `ApplyAfterCommit` after the commit, under `IAccountSettlementGate.RunExclusively(payer)`. |
| Show a byte amount (capacity or traffic) | Bytes are the only wire/database unit. Input forms use a fixed GB unit (`gigabytesToBytes`/`bytesToGigabytes`); every list, tooltip and report prints the largest fitting unit through one formatter — `printCapacity` (server capacity) / `printTraffic` (account traffic), both the same 1024 ladder. Never print raw bytes and never re-implement the ladder (Docs/24 D8; account plan lines go through `accountSummary`). |
| Show or take a money amount | Toman is the only wire/database unit (Docs/35): `Wallet.Amount`, `Invoice.TotalPrice/WalletDeduction/Payable`, `History.Price`, `UserGroup.Threshold` and the calculator scripts' `PlanQuote.Price` are all real Toman — never scale a value on either side of the API. Every display prints the number 1:1 through `printMoney` (fa-IR digits, `Number.isFinite` guard); the only converted surface is the admin users-list balance column, ÷1000 through `printHezarToman` with the «هزار تومان» label — never re-implement either. Money inputs are Toman and go to the wire unchanged. Amounts and balance sums stay INT (`IssueTopUp` is capped at 5,000,000 so a wallet's net SUM stays far inside INT — Docs/35 D8). |
| Build or restyle a form field, a hint, a mode toggle, or set a color in the frontend | Follow the Docs/38 canonical patterns: auth pages = `c-input-group` with icon prepend + placeholder; admin modal forms = `cLabel` above the field + `cFormControl` (grid `row g-3`); input-group is reserved for icons, units, prefix/suffix (the VPN-username prefix) and actions — never for long Persian labels. Block-level hints go in `c-callout`, mode toggles in `btn-check` + `cButton` label, booleans in `form-switch`. Colors come from `--cui-*` variables — no raw hex outside `_theme.scss` and brand colors, and never the CoreUI-v5-dead `bg-light-*` classes. The guard is `yarn check-theme` (`Frontend/scripts/check-theme.mjs`); the repo has no CI runner to hook. Every phase-executing session records its result in Docs/38 §5. |
| Validate a mobile number or the email/mobile pair in any profile form | One shared `MobileValidators` (`@services/validators/mobile-validators.ts`, Docs/49): the client enforces the **same strict pattern as the backend** `^(\+\d{2}|0)\d{10}$` (`AccountBusiness.MobileNumberPattern`) and `normalizeControl` maps Persian/Arabic-Indic digits and pasted separators to ASCII on the field's blur and at the top of every submit — never during typing (JS `\d` is ASCII-only; a Persian-digit number fails every pattern silently). The email/mobile pair rule «ایمیل یا موبایل» is the group validator `MobileValidators.emailOrMobile` (error on the email control), never an unconditional email `required`. Every validated field carries a `<c-form-feedback>` **and its input binds `[valid]` from the control state** (the register pattern — a `fieldValid` helper; Docs/49 D7): `c-form-feedback` is CSS-hidden (`invalid-feedback` = `display:none`) until its sibling **input** carries `is-invalid`, and `cFormControl` only sets that from its own `[valid]` input — never from the Angular control — so without the binding the message never displays; `CaptchaInputComponent` renders its own empty-code feedback behind its `submitted` input (never beside the component host). Messages come from the shared keys `global.validations.mobile` / `global.validations.email-or-mobile`. |
| Move a VPN account in or out of `Blocked` | Only `DebtCascadeService` sets/clears `VpnAccountStatus.Blocked` (CAS `SetStatusFrom`: Blocked replaces only Active; Active only from Blocked). `set-account-status` refuses `Blocked` and refuses `Active` on an account with a rejected purchase; panel `set-status` skips such accounts on reactivation. Blocked accounts are excluded from the hourly monitoring list and the sweep treats them as invalid (disabled) — the sweep never re-enables. |
| List a user's VPN accounts, or render an account status badge | User-facing lists (login, `get-user`/`full-info`, `GET /api/vpn/accounts`) go through **one** read — `GetAccountsOverview([username])` + `UserVpnAccountModel.Of` — and include **every** status, `Deactivated` included (Docs/31 D1: the switcher must offer the revival target; the sweep/threshold paths keep `GetVisibleBy*`). The badge is the **display state** from the shared helper (`accountStatusTitle`/`accountStatusColor` in `@services/message-handler/account-status.ts`): the four stored statuses plus the derived «اتمام پلن» that replaces «فعال» while the account is Active and its plan is spent (`planExhausted` — since Docs/50 phase 5 the timeline decides: the overview's `AccountEntitlement` join answers `HasUsablePlan`, the view test is only the fallback of an unmaterialized row; a `queuedCount` rides the row and the switcher shows a muted +N badge). Per-account dashboard widgets render only for `status === Active` (`UserService.hasOperableAccount`). |
| Renew a `Deactivated` (abandoned) VPN account | Allowed, and it **revives** it (Docs/31 D3, amending Docs/22 D12): issuance accepts the account, the settlement performs `SetStatusFrom(id, Deactivated→Active)` inside its transaction and re-provisions (`SyncUserAndActive`/`MigrateUserRealm` — both adapters upsert a user the 40-day sweep removed). Suspended (D-A) and Blocked (debt) are still refused at issuance. |
| Change wallet/renewal/invoice SQL | Add a real-database test next to `ReceiptReviewRepositoryTest` (`OutSourceLevelServiceInitializer` + `DbScenario`): the catalog is shared by the class, so seed unique usernames and assert containment for grouped queries. Pass TINYINT parameters as `byte` (SqlClient has no `sbyte` mapping). |
| Add a test class | Its prerequisite tag follows its harness: scenario classes inherit `Vm` from `HttpHandler`; a member of a VM collection or a real-database class carries `[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]` / `.Mssql` itself, like its neighbours; anything else stays untagged and thereby claims to need no infrastructure. `PrerequisiteTagTest` fails on a class whose tag disagrees with its harness. Never skip a test for a missing prerequisite — leave it out of a run with the filter instead. |
| Add an API endpoint | Inherit `ResultHandlerController`, call `LoadJobContext(target?)`, return `ApiResult`/`ApiResult<T>`. Use `SafeApiResult(...)` to normalize. A body/query-binding DTO that the action unpacks (never passed to Application as an object) is a `*Request` class in `Backend/Portal/Requests/` — one class per file, never inline in the controller (`PhotonBypass.Portal.Context` no longer exists); a payload the application takes as an object stays in `Application/<Area>/Model/` (Docs/08 §Request DTOs). |
| Throw a user-facing error | `throw new UserException(message, detail, httpCode)` — the message is shown to the user on both transports (in-band `ApiResult` and the exception-middleware body, both serialize camelCase — Docs/32 D2); `detail` is dev-only. `UserException` is the only user-visible error level and logs `Log.Warning`; everything else is a system error (500 + the fixed message + `Log.Error` — Docs/32 D1/D4). |
| Add a background task | Hook into `Application/Management/JobInterval.cs` (Quartz, 60-min) or register a new Quartz job. The hourly order is load-bearing: usage sync (`UpdateTrafficData`) → first-auth activation read-back → grant transitions (`IGrantTransitionService`) → the `AccountEntitlement` pass → monitoring (warnings, abandonment, sweep) — each step runs in its own scope and a failure never stops the next. A job that writes rows must write only the columns it owns (a column-scoped repository call, never a full-entity `Save` of a row another job also writes). |
| Dispatch server application work after a commit | The transactional outbox (Docs/56 D6–D10): `IOutboxService.Enqueue` **inside** the caller's open transaction (the row commits atomically with the domain write), then `RunDueAsync` right after the commit — the first attempt runs as soon as the work is dispatched; the five-second `OutboxWorker` Quartz job is the safety net. One row per work key `(Kind, SourceId, DestinationId)`; the claim, the fenced outcome writes, the three-attempt/5-second schedule, terminal `Failed`, `Reactivate` (Continue) and `Close` (superseded) live on `IOutboxRepository` — never write `Outbox`/`OutboxAttempt` from anywhere else. A new effect implements `IOutboxEffectHandler` (one per `OutboxEffectKind`, resolved from DI) and is registered where its domain lands; an Uncertain result (lost ack) retries and the handler reconciles before re-sending. Never call a server-apply path directly from a settlement — enqueue and let the worker own the retries. |
| Queue a grant for User Manager | **Never assign a queued ordinary grant's profile** — the D8 queue probe (`UserManagerQueueProbeTest`, RouterOS 7.20.6) showed assigned ordinary profiles are `running` at assignment with their own end-times, so a pushed queued grant burns its validity while it waits. The push follows one rule (`GrantPushService`, evaluated at settlement and after every transition run): a live grant with `Renewal.AppliedAt` NULL is pushed when it is the head, **or** when it is first-auth and every grant ahead of it is applied; a successful push stamps `AppliedAt`, a failed one is retried by the next run. Never decide "already pushed" from the router: same-shape grants share a profile name. A User Manager assignment of a grant the panel shows ended is removed; the legacy head's component assignments stay until the first promotion behind it. Every profile carries `-u{n}` (`-u0` = unlimited) and `override-shared-users` (D6); `CheckUser` writes the user-level `shared-users` only when it creates the user. Terminal grant rows (`Renewal.State` `Consumed`/`Expired`/`Revoked`) never re-enter the timeline — `AccountEntitlementService.MapFacts` admits only `Queued`/`Active`, and a legacy row's NULL state is the marker of a migrated stacked grant (D11). |
| Stamp a grant transition, or read a grant's start | Only `IGrantTransitionService` stamps grant rows, through `IRenewalRepository.StampGrants` — column-scoped and conditional on the row's previous state (it returns the ids it changed, so a notice goes out once even when the hourly job and the x-ui collector race): `State`, a `StartAt` not yet stamped, a deadline only while `ActivationDate IS NULL`, and `UsageAtStart`. It stamps a queued grant that reached the head (`Queued → Active` with the observed start), a grant the timeline shows ended or expired (`Consumed`/`Expired`), and never a legacy NULL-state row. It runs hourly for every account and, for x-ui realms, inside the 300-second collector. `Renewal.StartAt` is never written at settlement (a head at purchase starts at `Created`); `MapFacts` hands a stamped start to the engine as the observed fact, which keeps a grant promoted by a traffic boundary from sliding forward — except an activated first-auth grant, whose window starts at `ActivationDate`. `Renewal.ActivationDeadlineDays` is snapshotted at settlement for first-auth grants only. Do not derive a transition anywhere else, and do not add a second writer of these columns. |
| Send a user notification | Give the owner's **warning channel** a new method on both `IEmailService` and `ISocialMediaService` (a template pair under `Backend/OutSource/EmailTemplates/`, listed in `OutSource.csproj`; the Telegram text; the no-op adapter), and dispatch social-first with the email fallback — the `GrantNoticeService`/`NotifSendServices` pattern (Docs/22 D5): the account's `SendWarning` opt-out applies, batched account/owner lookups, a capped send throttle, a History row per **delivered** notice. A failed send is logged and never retried into a duplicate. |
| Talk to Radius | Go through `IAccountRadiusSyncService` / `ISessionRadiusSyncService` (Infrastructure dispatchers). Never instantiate `RadDbContext` or `tik4net` directly in Application code. A data-plane **ability** is declared on the keyed `IInfraSessionRadiusSyncService` (`Abilities` + the member that implements it; a plane without it stubs `None` / `Unsupported` — the `GetFirstAuthEndTimes` pattern) and asked of the dispatcher (`SupportsTrafficRefresh`, `RefreshAccountTraffic`) with the kind-agnostic `TrafficRefreshOutcome`; nothing above Infrastructure names a kind for an ability and the frontend reads a capability flag (`plan-info.supportsTrafficRefresh`), never `kind` (Docs/43 D4). |
| Sync one account's usage on demand | `ISessionRadiusSyncService.RefreshAccountTraffic` → `XuiTrafficSync.RefreshAccount`: the worker's own writer core behind the per-realm token `xui-traffic-sync:{realmId}` (the worker waits unbounded, an on-demand call waits `XuiTrafficOptions:RefreshWaitSeconds` and then answers `Busy`). The on-demand path never stamps `Realm.LastTrafficSync` — that throttle is the worker's cadence guard and a stamp starves the realm — and a `DataPlaneBinding.LastPollAt` younger than `RefreshMinAgeSeconds` answers `Fresh` without a remote read. The customer surface is the dashboard button (`POST /api/plan/refresh-plan-state`), offered by the capability flag only and never called automatically on page load (Docs/43 D2, D5–D7, D9). |
| Touch the x-ui counter anchor or the poll time | Both live on **`DataPlaneBinding`** — one row per account, `IDataPlaneBindingRepository` (Docs/50 phase 6; Docs/17 D6 as amended): `CounterAnchor` (the cumulative counter's epoch; NULL = the first poll charges everything) and `LastPollAt` (the freshness signal). Never read or write `Renewal.LastSeenCounter`/`LastPollTime` — they are one-release leftovers: across the deploy window of the D11 anchor copy only `XuiTrafficAccounting.AnchorOf` may consult them (a renewal the previous release polled after the copy is the fresher truth; a purchase it settled after the binding's last poll voids the anchor), then they are dropped (root `TODO.md`). The accounting never touches storage: `XuiTrafficAccounting.Compute(…, counter_anchor, last_poll, …)` takes the anchor as parameters, and `XuiTrafficSync.Collect` writes the binding in the collector's transaction (the repositories share the scoped `LocalDbContext`). The panel never resets an x-ui counter (Docs/50 D7 as amended 2026-12-26), so a push never touches the anchor; a push for an existing client without a binding seeds the anchor with the live counter, so the first poll does not charge the client's lifetime counter. A counter that drops below the anchor (a manual reset) raises the epoch alarm and triggers a re-push of the current grant. A new binding row is created on first poll or first push; an account that was never synced has no row. |
| Run your own/probe clients on a Photon-managed server | Photon sweeps only accounts that have a `PlanState` row: the hourly `DeactivateInvalidRadiusUsers` disables listed panel usernames through `IInfraAccountRadiusSyncService.SweepDeactivateUsers` (x-ui and User Manager alike) and never touches an unknown client, so `probe` is safe from the sweep. It is still taken over if a panel account is registered under the same name (`SyncUserAndActive`): give your clients an email containing a dot (e.g. `ops.probe` — a dot cannot occur in a VPN username) or keep them on a separate inbound (Photon only reads `WebApiConfig.InboundId`). Never filter by name shape in the targeted sync paths — VPN usernames run to 32 chars (Docs/17 D17). |
| Change pricing | Code lives in the DB (`PricingPlan.CalculatorCode`) and is Roslyn-compiled into a stateless class `Calculator : IPlanCalculator` with `PlanQuote Compute(PlanCalcInput)`. Every `PlanQuote` axis is `required` — write `null` explicitly for unlimited; `PlanId` is stamped by the host. The host checks the output: `Price ≥ 0`, and a set axis is a real limit (`Days > 0`, `Connections ≥ 1`, `TrafficBytes > 0`, `1 ≤ Bandwidth ≤ 255`); the burst axis (Docs/37 D2) lives only in the calculator — `BandwidthBurst = null` means no burst, a set one needs its base and stays `base ≤ burst ≤ 255`, and there is no burst column on `PricingPlan` and no burst user input. A contract break is a compile error (`UserException`, diagnostics in the detail). One script per plan per process: it is compiled once, at startup (`PlanCalculatorWarmup`) or on first use, and an edit needs a restart (a changed script is reported once in the log). The website script is mirrored in `WebsitePlanCalculator.Source` and the guarded refresh block in `PricingPlan.sql` (its guard matches every pre-burst script text, so the hezar→Toman→burst chain completes in one batch run — Docs/37 §5) — change both; `PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource` pins them. See [Docs/05-infrastructure.md](Docs/05-infrastructure.md), [Docs/29-pricing-plans.md](Docs/29-pricing-plans.md). |
| Offer a plan choice in the purchase flow | `GET /api/plan/plans` (`IPlanApplication.Plans` → `PlanPurchase.List`) carries the axis bounds; a **null bound pair = open axis** — the form disables that menu and never sends the value, the calculator decides it (Docs/34 D1/D9). Options are multiples of the base up to the ceiling (traffic in whole GB, capped at 32767). The picker is the shared `ChoiceCardsComponent`; a stale renewal re-picks realm then plan, a normal renewal shows plans only, a first purchase realm then plan. The axis rows are the shared `AxisButtonsComponent` (Docs/36): time/traffic render as a contiguous colored ribbon, users/bandwidth as evenly spread buttons, one row per axis, horizontal scroll when the options overflow; an open axis shows a muted strip with the calculator's value — except bandwidth, whose row is hidden entirely when open. The bandwidth axis sends Mbps integers seeded from `PlanInfoModel.Bandwidth`. Estimate must stay priced exactly like the purchase (`PlanApplication.Estimate` mirrors `Renewal`/`NewAccount`: realm, live `State*`, selectability) — never quote with different inputs than the invoice will use. |
| Settle a plan purchase | The limits come from the invoice quote — `Invoice.PlanId` + the `Quote*` columns, read only through `PurchaseLimits.From` — and are never quoted again at settlement. `Invoice.Action` only routes (`PurchaseActionBuilder`: `{vpn}t`, `n|{vpn}t|{owner}o|{realm}r`); never put a limit back into it. The `u/d/g` tokens are a legacy fallback for invoices issued before the quote snapshot (they carry no burst — a legacy invoice settles without one, Docs/37 D1; and no first-auth token either — a legacy invoice settles without one, Docs/39 D3). Right before the remaining is read, the settlement syncs the account's usage on demand 
(`ISessionRadiusSyncService.RefreshAccountTraffic`) so the evaluation input is real: `Busy` or a failed read stops it 
before any write with a retry message (fail-closed), `Unsupported` (User Manager / RadiusDesk) proceeds on the 
periodic data (Docs/43 D1/D8). The usage input itself comes from `IPlanUsageReader` (the 
renewal columns for x-ui — Docs/46 D1), never from the view alone: a renewal can carry seeded usage the view's 
TrafficData sum has never seen (the migration cohort), and Radius realms keep the view through the reader's 
fallback. **The settlement appends a grant (Docs/50 D1, phase 5)** — `Renewal.State = Queued` behind an unconsumed 
head (a pending first-auth head included — the Docs/39 D5 refusal is lifted per D8), `Active` on a spent timeline; 
`LaterOf`/`StackRemainingTraffic` are gone and no merged projection is written (retired 2026-12-26). A head at 
settlement gets `UsageAtStart` = the account's current cumulative usage. The queue cap 
(`ManagementOptions:MaxQueuedGrants`, D9) is refused at issue and re-checked at settlement. The settlement then runs 
the Docs/50 D8 push rule (`GrantPushService`): a queued ordinary grant is not pushed; on x-ui the client is reconciled 
to the timeline's current grant under the realm token, with `total = live counter + remaining` and **no counter 
reset** (Docs/50 D7 as amended). |
| Build or sell a first-auth plan (شروع با اولین اتصال) | The flag lives on the plan (`PricingPlan.StartsOnFirstAuth` + `ActivationDeadlineDays`, 1..365, admin-checked with a friendly message before `CK_PricingPlan_FirstAuth`) and rides the quote snapshot: plan → `PlanQuote` (host-stamped, **never a script output** — the fields are non-`required` so existing Roslyn scripts compile untouched) → `Invoice.QuoteStartsOnFirstAuth/QuoteActivationDeadlineDays` → `PurchaseLimits` → `Renewal.FirstAuth/ActivationDate`. At settlement the initial `Renewal.ExpirationDate` is the **activation deadline** (`LaterOf(now, current_expiry) + deadline days` — Docs/39 D1), not the real expiry. A never-activated account rides the existing abandonment sweep with **no new enforcement code** (deadline → 7d/40d inactivity lifecycle from `VpnAccount.Created`); a purchase on a pending activation **queues behind it** (Docs/50 D8 lifted the Docs/39 D5 refusal — a queued first-auth grant's deadline counts from the previous grant's actual end). While pending, the time axis is exempt from `IsExhausted`/`IsFinishing` (the badge shows the derived «شروع نشده», which wins over «اتمام پلن»); the sweep deliberately keeps its own inline predicate. User Manager: the profile twin is `profile-u{n}[-tr{gigabytes}G][-ex{days}d][-sp[{burst}M]{rate}M]-fa` (the assigned twin ends `-as`; Docs/37 D3, Docs/50 D6) with `starts-when=first-auth` (same limitations, same config lock — Docs/39 D4; on the probed 7.20.6 the waiting profile still grants the auth). x-ui refuses the flag three times: `Plans()` filters fa plans off x-ui realms, `PlanApplication` throws before `IssuePlanInvoice`, and `AccountRadiusSyncXuiService.SyncUserAndActive` throws as the last line of defense. |
| Read back a first-auth activation | Never send `comment` on User Manager `user-profile/add`. The hourly `FirstAuthActivationSync` (JobInterval, after `UpdateTrafficData`) is the second writer of `Renewal.ExpirationDate` (Docs/17 D16 amended) and stamps `ActivationDate` and `ExpirationDate` once together. The candidate is the pending first-auth **head** (`GetPendingFirstAuth`: `State = Active` or the legacy NULL row), never the account's latest renewal and never a `Queued` row; the correction re-reads the row by id. The profile is looked up by its `-u{n}` name, with the pre-D6 name as the fallback. On read, accept a sole untagged username/profile match or the exact legacy assignment tagged `photon-renewal:{Renewal.Id}` when its end-time belongs to this renewal; otherwise use the minimum persisted `TrafficData.StartSession >= COALESCE(Renewal.StartAt, Renewal.Created)`, including zero-traffic sessions. Never use the latest session, poll time, or `PlanState.LastConnectTime`. A past expiry is valid when the first session truly occurred sufficiently long ago. `UserProfileModel.EndTime` is a **string** (`EndTimeAsDate()` parses it) — a waiting fa row answers the literal `not-yet-running`, which breaks a `DateTime?` binding. The read-back never filters by date (the API date literal is broken on 7.20.6 — Docs/27 F5): one exact profile row per username. See [Docs/39](Docs/39-first-auth-activation-deadline.md) D13. |
| Create or edit a pricing plan | Through the admin catalog only — `/plans` + `/api/pricing-plan` (`IPricingPlanApplication`): name/group are create-only, axis pairs are validated with friendly messages before the table's CHECKs, the script is compile-checked at save through `IPriceCalculator.ValidateScript` (an uncached one-off — never through `GetCalculator`, which returns the plan's *live* script and logs a bogus change warning), and plan + realm rows are written in one transaction. The editor also has a calculator tester (Docs/33 D10): `POST /api/pricing-plan/test` runs the textarea's **draft** script through `IPriceCalculator.TestScript` — the same uncached one-off semantics as `ValidateScript`, never the per-plan cache — with the admin's input and returns the full `PlanQuote` under the same `EnsureValid` contract a purchase applies. Deleting: the website plan and any invoiced plan are refused (`AnyInvoice` — `Invoice.PlanId` has no FK). Several active plans per group are storable by design (no single-active guard, Docs/33 D2) — the Docs/34 card picker takes the customer's choice; only a client that still sends no `PlanId` gets «پلن خرید مشخص نشده است!». |
| Read a wallet threshold | Through `IGroupThreshold` by `user_id` (`ThresholdOf` / `PurchaseFloor`) — never from options and never through the active-user lookup: a deactivated debtor keeps the floor of their group. The group threshold is `NOT NULL DEFAULT 0` since Docs/56 D4 (a NULL `ThresholdOf` answer now means *no group at all* — the groupless admin), and `PanelUser.PersonalThreshold` (Docs/56 D5) is storage only until the Phase 2 read path lands. |
| Pick a panel user by name on an admin surface (wallet target, an owner field) | Use the shared `UserPickerComponent` (`@components/user-picker`, Docs/47): a CoreUI-styled input with a Material autocomplete panel over the server-side search `GET /api/user/list?search=` — first page only, debounced, never a full client-side user list and never a plain free-text username input. The value stays a plain username (free text valid, server re-validates; `requireSelection` off). Bind `(optionSelected)` on the panel component, theme the panel only through `mat.autocomplete-overrides` in `scss/_material.scss`. |
| Run scripts on a NAS | Use `IProcessService` with a `ProcessContext` (shared variable bag). Variables are injected via `{key}` and validated against `^[ \-\.\w\d]+$`. See [Docs/07-server-bridge.md](Docs/07-server-bridge.md). |
| Touch a server's configuration or SSH key | The config lives as files, not in the DB: `IServerConfigStore` keeps `<id>.config` (camelCase JSON, hand-editable) and `<id>.key` in `ServerConfigOptions:Path` or `<vhost>/config/` beside `private/` (Docs/20 §8 D7–D12). `ServerEntity.Config` is attached by `ServerRepository` on every entity-returning read — never write it through `Save`, and never touch `JsonConfig` (legacy column, read only by the startup sweep). The **SSH private key is never part of the config content** (D5): no `sshConfig.privateKey` in a payload (400), no key in a GET/textarea/file/log; it travels only via `set-ssh-key` or the `sshKey` field beside a `config`. Secrets shown to an admin go through `ServerConfigMask` (`Mask` on read, `Restore` on write, sentinel `••••••`). Tests: unit-level hosts get `ServerConfigStoreMoq` (no file IO); scenario/DB fixtures get a per-fixture temp folder (`Factory.ConfigDirectory`). |
| Reach a server whose management API listens on loopback | Follow [Docs/25-server-channel.md](Docs/25-server-channel.md): the row's `Config.Transport` is `SshTunnel` — SSH key, pinned host key, loopback port-forward; never a database and never a public listener for management traffic. `Direct` (the default, also for rows without `Transport`) stays for servers whose API is reachable as configured. Learn a missing pin with the admin connection test (`POST /api/server/test-connection` — the discovery connect stops before authentication). |
| Open an SSH session to a server | Only through the handlers. Commands: `ISshHandler.ConnectTo(server)`; x-ui: its `HttpClient` comes from `IXuiHttpClientProvider`; User Manager: `ITik4NetHandler.ConnectTo`. Nothing outside `Backend/ServerBridge/Tunnel/` touches `ISshTunnelPool`, `SshClient` or `ForwardedPortLocal`. |
| Run a command over SSH | `ISshHandler.ConnectTo(server)`, then `using var connection` and `connection.Execute(command, out result)`. `false` = the command failed (non-empty stderr, positive exit status, or on RouterOS an error line on stdout) with the text in `result` — the same on both transports. Only a timeout and a lost connection throw. |
| Recover from a dead tunnel | On the forward path call `ISshTunnelPool.Fault(server.Id, session.Generation, reason)` with the session the call went through (x-ui: `IXuiHttpClientProvider.ReportTransportFailure`) and let the next call reconnect; a late report of an old generation never closes a newer session. Never dispose or rebuild the pooled session yourself, and never retry a client write blindly (Docs/25 §4.5). |
| Open a User Manager API connection | Take the per-server token first — `using var token = await synchronization.GetToken(radius.Name);` before `ITik4NetHandler.ConnectTo`, as every method of `SessionRadiusSyncUserManagerService` does. A second connection through the same forward stalls while the first is still reading and the 15 s open timeout then drops the tunnel out from under that read (Docs/27 R3). |
| Filter User Manager sessions by date | Through the API keep the ISO `s` literal (`index.AddSeconds(-1).ToString("s")` → `?>started=2026-11-22T13:01:41`): RouterOS evaluates it correctly. In the console `where` use a quoted space literal (`"2026-11-29 07:01:41"`) or a time-typed variable — an unquoted `T` literal is typed as a string and the comparison matches every row (Docs/27 F1). Never "fix" the API literal to the console format. **Version note (Docs/27 F5): on RouterOS 7.20.6 — the test VMs — the API date filter selects nothing while the console's quoted literal works; the API literal was verified on VM04 (7.21.4) only.** |
| Seed User Manager sessions in a test | No PPP client: the fake NAS (`Backend/Tests/Initializer/FakeNas*.cs`, Docs/27 §9) sends RADIUS accounting from the host — `FakeNasRouter` enables UM and adds the `it-nas` router entry, `FakeNasSessions` plants closed/open rows. Accounting-Requests carry **no** `Message-Authenticator` (RouterOS drops them), Access-Requests must carry one. Clean up in `finally` **before** removing the users and by `nas-ip-address` (`FakeNasProbe.CleanupAsync`): `OutSourceLauncher` restores a VM once per run, so a leftover reaches the next test of the same run. |
| Write or edit any document | Follow the documentation-language rule above: agent docs (`AGENTS.md`, `Docs/`, technical READMEs) English; user docs (`TODO.md`, `IDEAS.md`, root `README.md`, `Archive/`) Persian — never translate one into the other, new/rewritten text in the target language, and a Persian line always starts with a Persian word (Latin identifiers only inside the sentence). Doc numbers are unique and permanent — fix collisions at merge (re-pointing docs, code comments and spec names), never backfill an empty number. No line of `AGENTS.md` may exceed 2,000 characters (the Read tool truncates longer lines). |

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
- [Docs/14-defects-audit.md](Docs/14-defects-audit.md) — prioritized defect/security/performance audit of issues **not** in `Archive/TODO.md` (fix tracking lives there)
- [Docs/15-payment-p2.md](Docs/15-payment-p2.md) — P2 payment and the receipt-review / debt-cascade phase. Implemented 2026-12-01.
- [Docs/16-multi-server-panel.md](Docs/16-multi-server-panel.md) — multi-server panel: RadiusDesk rename, x-ui dispatch / identity / UUID rotation. Implemented; open items listed inside.
- [Docs/17-xui-traffic.md](Docs/17-xui-traffic.md) — x-ui traffic model: delta rows, renewal-hosted decision columns, server-side enforcement. Implemented.
- [Docs/18-test-coverage.md](Docs/18-test-coverage.md) — test coverage governance: commands, baseline, requirement → test matrix. Living document.
- [Docs/19-deploy-runbook.md](Docs/19-deploy-runbook.md) — first-release Plesk deploy runbook. In use since 2026-11-29.
- [Docs/20-admin-panel-roles.md](Docs/20-admin-panel-roles.md) — admin panel roles (superseded by the Docs/40 ladder) and §8 server configs as files. Implemented.
- [Docs/21-social-media-telegram-channel.md](Docs/21-social-media-telegram-channel.md) — channel-neutral social service and Telegram chat binding. Implemented.
- [Docs/22-panel-user-vpn-split.md](Docs/22-panel-user-vpn-split.md) — `PanelUser` + `VpnAccount` split, N accounts per user, realm choice at purchase. Implemented; D3/D12 amended later.
- [Docs/23-xui-local-test-vm.md](Docs/23-xui-local-test-vm.md) — test isolation: no live servers; the local VirtualBox x-ui panel is the only integration target. In force.
- [Docs/24-server-capacity-realm-title.md](Docs/24-server-capacity-realm-title.md) — byte-based server capacity, customer-facing realm title, the byte/money unit rule. Implemented.
- [Docs/25-server-channel.md](Docs/25-server-channel.md) — SSH key + tunnel channel to servers. Implemented 2026-11-26; open: the idle-hour worker observation.
- [Docs/26-admin-renewal-payer-exception.md](Docs/26-admin-renewal-payer-exception.md) — admin renewal payer exception. Spec; the live payer matrix is Docs/40 D3.
- [Docs/27-user-manager-session-sync.md](Docs/27-user-manager-session-sync.md) — User Manager session sync: incident, token caps, nightly router cleanup. Shipped 2026-11-30; open: connection-state cache, sync-window query.
- [Docs/28-pricing-groups.md](Docs/28-pricing-groups.md) — pricing groups and the wallet threshold on the group. Implemented.
- [Docs/29-pricing-plans.md](Docs/29-pricing-plans.md) — purchase plans, the typed calculator and the invoice quote snapshot. Implemented.
- [Docs/30-idea-1-execution.md](Docs/30-idea-1-execution.md) — idea 1 execution record. Implemented; the slice-3 remainder is open.
- [Docs/31-account-switcher-statuses-revival.md](Docs/31-account-switcher-statuses-revival.md) — account switcher, derived status badge, revival renewal for `Deactivated`. Implemented 2026-12-03.
- [Docs/32-error-management.md](Docs/32-error-management.md) — two-level error model and one wire shape on both transports. Implemented 2026-12-04.
- [Docs/33-pricing-plan-admin-crud.md](Docs/33-pricing-plan-admin-crud.md) — admin pricing-plan CRUD and the calculator tester. Implemented 2026-12-04.
- [Docs/34-renewal-plan-picker.md](Docs/34-renewal-plan-picker.md) — plan/realm card picker and estimate priced like the purchase. Implemented 2026-12-04; open: receipt-amount reconciliation, pending-invoice expiry.
- [Docs/35-money-unit-standard.md](Docs/35-money-unit-standard.md) — Toman as the only money unit. Implemented 2026-12-04.
- [Docs/36-renewal-axis-ui.md](Docs/36-renewal-axis-ui.md) — `AxisButtonsComponent` and the bandwidth axis. Implemented 2026-12-05.
- [Docs/37-combined-bandwidth-burst.md](Docs/37-combined-bandwidth-burst.md) — combined bandwidth (burst). Implemented 2026-12-05.
- [Docs/38-coreui-ui-unification.md](Docs/38-coreui-ui-unification.md) — CoreUI theme unification. Closed 2026-12-06; phase 11 was not executed.
- [Docs/39-first-auth-activation-deadline.md](Docs/39-first-auth-activation-deadline.md) — first-auth plans: activation deadline, `-fa` profile twin, activation read-back (D13). Implemented 2026-12-05; D13 on 2026-12-14.
- [Docs/40-user-type-ladder.md](Docs/40-user-type-ladder.md) — the ordered `PanelUser.[Type]` ladder, ownership rule, payer matrix. Implemented 2026-12-07; open: physical removal of `Role`/`UserType`.
- [Docs/42-account-prefix.md](Docs/42-account-prefix.md) — account-prefix namespace and the global new-account freeze. Implemented 2026-12-07.
- [Docs/43-on-demand-traffic-sync.md](Docs/43-on-demand-traffic-sync.md) — on-demand usage sync of one account. Implemented 2026-12-08; open: User Manager refresh.
- [Docs/44-onbehalf-first-purchase.md](Docs/44-onbehalf-first-purchase.md) — on-behalf first purchase from the renewal form. Implemented 2026-12-09.
- [Docs/46-migration-traffic-rebaseline.md](Docs/46-migration-traffic-rebaseline.md) — migration-cohort traffic re-baseline. Implemented 2026-12-13; production re-baseline is an operator decision.
- [Docs/47-user-picker.md](Docs/47-user-picker.md) — searchable panel-user picker. Implemented 2026-12-06; open: the visual dev-run check.
- [Docs/48-history-admin-all-records.md](Docs/48-history-admin-all-records.md) — history page: description column, admin all-records endpoint. Implemented 2026-12-09.
- [Docs/49-form-validation-feedback.md](Docs/49-form-validation-feedback.md) — shared `MobileValidators` and visible field feedback. Implemented 2026-12-11 (D7 on 2026-12-12).
- [Docs/50-sequential-renewal.md](Docs/50-sequential-renewal.md) — sequential renewal: one plan model for Radius and x-ui, `PlanState` consumer classification. Phases 1–7 and 9 implemented 2026-12-23 … 2026-12-26 (push rule with `AppliedAt`, per-grant usage offset, D6, x-ui current-grant push without a reset); Q9 closed 2026-12-28; phase 8 (D5) is still open.
- [Docs/51-renewal-payment-scenarios.md](Docs/51-renewal-payment-scenarios.md) — agreed product rules for threshold renewals, open bills, purchase rejection, invoice recovery and financial blocking. Implementation pending.
- [Docs/52-renewal-payment-technical-design.md](Docs/52-renewal-payment-technical-design.md) — agreed design for invoice and purchase status, estimate, settlement, threshold sweep and transactional outbox recovery. Implementation pending.
- [Docs/53-wallet-money-flows.md](Docs/53-wallet-money-flows.md) — every counted wallet credit and debit: actor, stages, approval and rejection. Catalogue of the Docs/51–52 target model; written 2026-12-29.
- [Docs/54-renewal-payment-implementation-plan.md](Docs/54-renewal-payment-implementation-plan.md) — phase tracker, completion criteria and release boundaries for the finance implementation, D5 refunds and legacy counter cleanup.
- [Docs/55-finance-migration-baseline.md](Docs/55-finance-migration-baseline.md) — production baseline, Phase 0 cohort upgrade rules and first-sweep preview. Closed 2026-12-29; fixture classes land with Phase 1+.
- [Docs/56-finance-phase1-foundation.md](Docs/56-finance-phase1-foundation.md) — finance Phase 1: `InvoiceStatus`/`PurchaseOutcome`/`ReceiptAmount`, the mandatory group threshold, the personal threshold column, the D2 boundary block, the transactional outbox and its worker. Implemented 2026-12-29.

---

## Known gaps / starting points

The platform is functional for the customer-facing flow. The operational detail of every gap below lives in [Docs/12-current-state.md](Docs/12-current-state.md) («Known gaps moved from AGENTS.md»). Incomplete or one-release items:

- **`Backend/Admin` host** — empty skeleton; the management panel lives in Portal. See Docs/12.
- **`SetOVpnCertificate`** — deferred to the OpenVPN phase. See Docs/12.
- **WhatsApp** — future adapter on `ISocialMediaService`. See Docs/12.
- **x-ui integration tests** — implemented on the local test VM (Docs/23). See Docs/12.
- **Google Auth** — README phase 5. See Docs/12.
- **Server channel** — implemented (Docs/25); open: idle-hour worker observation. See Docs/12.
- **User Manager session sync** — Docs/27; open: connection-state cache, sync-window query. See Docs/12.
- **Server config legacy column** — one-release leftover (Docs/20 D11). See Docs/12.
- **Link builder address source** — inbound `externalProxy` is not read. See Docs/12.
- **Receipt review + debt cascade** — implemented 2026-12-01 (Docs/15). See Docs/12.
- **Pricing groups & plan quotes** — implemented; slice-3 remainder open (Docs/30). See Docs/12.
- **Retired configuration key** — `WalletDeactivationThreshold` (Docs/28 D4). See Docs/12.
- **Retired panel-user columns** — `Role`/`UserType`, one release (Docs/40). See Docs/12.
- **Account switcher** — implemented 2026-12-03 (Docs/31). See Docs/12.
- **Combined bandwidth burst** — implemented 2026-12-05 (Docs/37). See Docs/12.
- **CoreUI theme unification** — closed 2026-12-06 (Docs/38). See Docs/12.
- **First-auth renewal** — implemented 2026-12-05; read-back rule is Docs/39 D13. See Docs/12.
- **On-demand usage sync** — implemented 2026-12-08 (Docs/43); open: User Manager refresh (`TODO.md`). See Docs/12.
- **Sequential renewal** — phases 1–7 and 9 implemented 2026-12-23 … 2026-12-26. Q9 closed 2026-12-28. Open: grant revoke with refund (phase 8). See Docs/12.

See [Docs/12-current-state.md](Docs/12-current-state.md) for the full list and where to start for each, and the live `TODO.md` for the open backlog.
