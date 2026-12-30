# Docs/00-index.md — Documentation map

> **خلاصه**: نقشه‌ی مستندات؛ لایه‌ی مرجع (۰۰–۱۴) به‌ترتیب خوانده می‌شود و سوابق تصمیم (۱۵ به بعد) با شماره‌ی یکتا و زمانی پیدا می‌شوند. زبانِ اسنادِ agent انگلیسی است (قاعده‌ی زبان: `AGENTS.md` §Documentation language).

This map lists every file of the `Docs/` set. **00–14 are the reference layer** (read in
order). **15+ are decision records**, numbered chronologically with unique numbers: a
number is never reused, and 41 and 45 were never used — they stay empty. Records up to 46
carry a Persian body behind an `> **English summary**` blockquote — read the summary
first; new and rewritten text is English (language rule: `AGENTS.md` §Documentation
language). Numbers 47–49 were assigned on 2026-12-18 when the 40/43 collisions were
resolved, so their land dates precede their numbers. Numbers 51–52 were assigned on
2026-12-26 when the threshold-renewal records of `treshold-on-renewal` (formerly 45 and
47) were moved to the next free numbers on the `develop` merge. Number 53 was assigned
on 2026-12-29 for the wallet money-flow catalogue.

## Reference layer (00–14)

| # | File | Purpose |
|---|---|---|
| 00 | [00-index.md](00-index.md) | This map. |
| 01 | [01-overview.md](01-overview.md) | Product overview: two websites, actor types, external resources, phasing. |
| 02 | [02-architecture.md](02-architecture.md) | Projects, dependencies and the DI composition root. |
| 03 | [03-domain.md](03-domain.md) | Entities ↔ tables, enums and the business rules. |
| 04 | [04-application.md](04-application.md) | Application services, transactions and `JobInterval`. |
| 05 | [05-infrastructure.md](05-infrastructure.md) | Repositories, Dapper, entity events and `PriceCalculator`. |
| 06 | [06-radius-integration.md](06-radius-integration.md) | Dual-Radius sync (RadiusDesk + User Manager). |
| 07 | [07-server-bridge.md](07-server-bridge.md) | SSH / Process / Script engine on servers. |
| 08 | [08-portal-api.md](08-portal-api.md) | The full REST endpoint table. |
| 09 | [09-database.md](09-database.md) | MSSQL schema, the `TotalPlanState` view, the Radius database, data migrations. |
| 10 | [10-frontend.md](10-frontend.md) | Angular 19 application summary. |
| 11 | [11-business-flows.md](11-business-flows.md) | End-to-end scenarios (register, renew, traffic, …). |
| 12 | [12-current-state.md](12-current-state.md) | Implemented vs. stub, open items and where to start for each. |
| 13 | [13-xray-integration.md](13-xray-integration.md) | x-ui data-plane integration: adapter, source of truth, traffic model. |
| 14 | [14-defects-audit.md](14-defects-audit.md) | Prioritized defect / security / performance audit (C/H/M/L, phases P0–P5). |

## Decision records (15+, chronological)

| # | File | Subject | Status |
|---|---|---|---|
| 15 | [15-payment-p2.md](15-payment-p2.md) | P2 payment: card-to-card + receipt + wallet, and the receipt-review phase (`IDebtCascadeService`). | Implemented 2026-12-01. |
| 16 | [16-multi-server-panel.md](16-multi-server-panel.md) | Multi-server panel: RadiusDesk rename, x-ui dispatch / identity / UUID rotation. | Implemented; open items listed inside. |
| 17 | [17-xui-traffic.md](17-xui-traffic.md) | x-ui traffic model: delta rows, renewal-hosted decision columns, server-side enforcement, collector. | Implemented. |
| 18 | [18-test-coverage.md](18-test-coverage.md) | Test coverage governance: commands, baseline, requirement → test matrix, known gaps. | Living document — every test change updates its row. |
| 19 | [19-deploy-runbook.md](19-deploy-runbook.md) | First-release Plesk deploy runbook: secrets loader, startup guard, DB install, publish. | In use since the first publish (2026-11-29). |
| 20 | [20-admin-panel-roles.md](20-admin-panel-roles.md) | Admin panel: role model (superseded by the Docs/40 ladder), access matrix, §8 server configs as files. | Implemented; the role axis was superseded 2026-12-07. |
| 21 | [21-social-media-telegram-channel.md](21-social-media-telegram-channel.md) | Channel-neutral `ISocialMediaService`, runtime channel selection, one-time-code Telegram chat binding. | Implemented. |
| 22 | [22-panel-user-vpn-split.md](22-panel-user-vpn-split.md) | `PanelUser` + `VpnAccount` split: N accounts per user, the D3 username rule, realm choice at purchase. | Implemented; D3's base and D12 were amended later (Docs/42, Docs/31). |
| 23 | [23-xui-local-test-vm.md](23-xui-local-test-vm.md) | Test isolation: no live servers, the local VirtualBox x-ui panel as the only integration target. | In force. |
| 24 | [24-server-capacity-realm-title.md](24-server-capacity-realm-title.md) | Byte-based server capacity, customer-facing realm title, the byte/money unit rule (D8). | Implemented. |
| 25 | [25-server-channel.md](25-server-channel.md) | SSH key + tunnel channel to servers: loopback port-forward, session pool, connection test. | Implemented 2026-11-26; open: the idle-hour worker observation. |
| 26 | [26-admin-renewal-payer-exception.md](26-admin-renewal-payer-exception.md) | Admin renewal payer exception: actor vs. payer separation. | Spec; the live payer matrix is Docs/40 D3. |
| 27 | [27-user-manager-session-sync.md](27-user-manager-session-sync.md) | User Manager session sync: incident, token caps, nightly router cleanup. | Shipped 2026-11-30; open: connection-state cache, sync-window query. |
| 28 | [28-pricing-groups.md](28-pricing-groups.md) | Pricing groups (idea 1, part 1): `UserGroup` and the wallet threshold on the group. | Implemented. |
| 29 | [29-pricing-plans.md](29-pricing-plans.md) | Purchase plans, the typed calculator and the invoice quote snapshot. | Implemented. |
| 30 | [30-idea-1-execution.md](30-idea-1-execution.md) | Idea 1 execution record: closed decisions, four slices, review findings. | Implemented; the slice-3 remainder is open. |
| 31 | [31-account-switcher-statuses-revival.md](31-account-switcher-statuses-revival.md) | Account switcher: every account listed, derived status badge, revival renewal for `Deactivated`. | Implemented 2026-12-03. |
| 32 | [32-error-management.md](32-error-management.md) | Two-level error model (`UserException` vs. system) and one wire shape on both transports. | Implemented 2026-12-04. |
| 33 | [33-pricing-plan-admin-crud.md](33-pricing-plan-admin-crud.md) | Admin pricing-plan CRUD (`/plans`, `/api/pricing-plan`) and the calculator tester. | Implemented 2026-12-04. |
| 34 | [34-renewal-plan-picker.md](34-renewal-plan-picker.md) | Plan/realm card picker, axis menus, estimate priced exactly like the purchase, flow fixes. | Implemented 2026-12-04; open: receipt-amount reconciliation, pending-invoice expiry. |
| 35 | [35-money-unit-standard.md](35-money-unit-standard.md) | Toman as the only money unit; `printMoney`; the hezar-toman admin column. | Implemented 2026-12-04. |
| 36 | [36-renewal-axis-ui.md](36-renewal-axis-ui.md) | `AxisButtonsComponent` (ribbon / spread rows) and the bandwidth axis. | Implemented 2026-12-05. |
| 37 | [37-combined-bandwidth-burst.md](37-combined-bandwidth-burst.md) | Combined bandwidth (burst): calculator-only axis, User Manager limitation, profile names. | Implemented 2026-12-05. |
| 38 | [38-coreui-ui-unification.md](38-coreui-ui-unification.md) | CoreUI theme unification, phases 1–10, and `yarn check-theme`. | Closed 2026-12-06; phase 11 was not executed. |
| 39 | [39-first-auth-activation-deadline.md](39-first-auth-activation-deadline.md) | First-auth plans: activation deadline, the `-fa` profile twin, activation read-back (D13). | Implemented 2026-12-05; D13 on 2026-12-14. |
| 40 | [40-user-type-ladder.md](40-user-type-ladder.md) | The ordered `PanelUser.[Type]` ladder, ownership rule, payer matrix, `set-type`. | Implemented 2026-12-07; open: physical removal of the `Role`/`UserType` columns. |
| 42 | [42-account-prefix.md](42-account-prefix.md) | Account-prefix namespace and the global new-account freeze (`AllowNewAccount`). | Implemented 2026-12-07. |
| 43 | [43-on-demand-traffic-sync.md](43-on-demand-traffic-sync.md) | On-demand usage sync of one account: ability model, per-realm token, dashboard refresh. | Implemented 2026-12-08; open: User Manager refresh, four legacy kind branches. |
| 44 | [44-onbehalf-first-purchase.md](44-onbehalf-first-purchase.md) | On-behalf first purchase from the renewal form. | Implemented 2026-12-09. |
| 46 | [46-migration-traffic-rebaseline.md](46-migration-traffic-rebaseline.md) | Migration-cohort traffic re-baseline: `IPlanUsageReader`, admin dry-run command. | Implemented 2026-12-13; the production re-baseline is an operator decision. |
| 47 | [47-user-picker.md](47-user-picker.md) | Searchable panel-user picker (`UserPickerComponent`) and the Material autocomplete theming. | Implemented 2026-12-06; open: the visual dev-run check. |
| 48 | [48-history-admin-all-records.md](48-history-admin-all-records.md) | History page: description column, admin all-records endpoint, search, paging. | Implemented 2026-12-09. |
| 49 | [49-form-validation-feedback.md](49-form-validation-feedback.md) | Shared `MobileValidators`, the email-or-mobile pair rule, visible field feedback. | Implemented 2026-12-11 (D7 on 2026-12-12). |
| 50 | [50-sequential-renewal.md](50-sequential-renewal.md) | Sequential renewal: one plan model (grants, timeline engine, entitlement, reconciler) for Radius and x-ui. | Phases 1–7 and 9 implemented (2026-12-23 … 2026-12-26); Q9 closed 2026-12-28; phase 8 (D5) is still open. |
| 51 | [51-renewal-payment-scenarios.md](51-renewal-payment-scenarios.md) | Threshold renewals, open bills, purchase rejection, invoice recovery and financial blocking. | Product rules agreed. Implementation pending. |
| 52 | [52-renewal-payment-technical-design.md](52-renewal-payment-technical-design.md) | Invoice and purchase status, estimate, settlement, threshold sweep and transactional outbox recovery. | Technical design agreed. Implementation pending. |
| 53 | [53-wallet-money-flows.md](53-wallet-money-flows.md) | Every path that increases or decreases counted wallet money: actor, stages, approval and rejection. | Catalogue of the Docs/51–52 target model; written 2026-12-29; implementation is pending. |
| 54 | [54-renewal-payment-implementation-plan.md](54-renewal-payment-implementation-plan.md) | Implementation sequence, dependencies, completion criteria and release boundaries for Docs/50–53. | Phase tracker. |
| 55 | [55-finance-migration-baseline.md](55-finance-migration-baseline.md) | Production baseline, Phase 0 cohort upgrade rules, cutover decisions and first-sweep preview. | Closed 2026-12-29 (V1–V5); fixture classes land with Phase 1+. |
| 56 | [56-finance-phase1-foundation.md](56-finance-phase1-foundation.md) | Finance Phase 1: the `InvoiceStatus`/`PurchaseOutcome`/`ReceiptAmount` migrations, the mandatory group threshold, the personal threshold column, the Docs/55 D2 boundary block, and the transactional outbox with its worker. | Implemented 2026-12-29. |
| 57 | [57-finance-phase2-receipts-and-blocking.md](57-finance-phase2-receipts-and-blocking.md) | Finance Phase 2 receipts, invoice-backed wallet credits and financial blocking. | See Docs/54 Phase 2. |

## Read this file when…

| You want to… | Read |
|---|---|
| Understand the product in plain terms | [01-overview](01-overview.md) |
| Add/rename a project or wire a new DI registration | [02-architecture](02-architecture.md) |
| Add/change an entity, enum, or business rule | [03-domain](03-domain.md) |
| Add a use-case or a background job | [04-application](04-application.md) |
| Add a repository or change data access | [05-infrastructure](05-infrastructure.md) |
| Work with RadiusDesk or Mikrotik UserManager | [06-radius-integration](06-radius-integration.md) |
| Write/debug a NAS script or SSH command | [07-server-bridge](07-server-bridge.md) |
| Add/verify an HTTP endpoint | [08-portal-api](08-portal-api.md) |
| Change the DB schema or understand plan-state math | [09-database](09-database.md) |
| Change a frontend page/route | [10-frontend](10-frontend.md) |
| Trace a real user journey (register → renew → warn) | [11-business-flows](11-business-flows.md) |
| Find a stub to implement | [12-current-state](12-current-state.md) |
| Understand the Xray/x-ui data-plane integration plan | [13-xray-integration](13-xray-integration.md) |
| Find/prioritize a defect, security, or performance issue | [14-defects-audit](14-defects-audit.md) |
| Implement/verify the P2 payment flow (card-to-card, receipt, wallet) or the receipt review and debt cascade | [15-payment-p2](15-payment-p2.md) |
| Continue the multi-server panel / x-ui adapter work (D1-D4 decisions, open T1-T5) | [16-multi-server-panel](16-multi-server-panel.md) |
| Implement/verify the x-ui traffic model, collector, per-dataplane decision reads (D5-D14) | [17-xui-traffic](17-xui-traffic.md) |
| See test coverage status / find coverage gaps / know which tests cover a flow | [18-test-coverage](18-test-coverage.md) |
| Deploy to the Plesk host / manage production secrets (`private/secrets.json` + guard) | [19-deploy-runbook](19-deploy-runbook.md) |
| Implement/verify the admin-panel roadmap, or touch server configs as files / the masked config modal (§8) | [20-admin-panel-roles](20-admin-panel-roles.md) |
| Wire or extend the channel-neutral social channel (Telegram chat binding, reset and warning notices) | [21-social-media-telegram-channel](21-social-media-telegram-channel.md) |
| Implement/verify the panel-user ↔ VPN-account split (multi-account, realm choice, per-account status) | [22-panel-user-vpn-split](22-panel-user-vpn-split.md) |
| Build/extend the local x-ui test VM and its integration tests, or check what test targets are allowed | [23-xui-local-test-vm](23-xui-local-test-vm.md) |
| Set a server capacity, show a realm name to a customer, or seed a server through raw SQL | [24-server-capacity-realm-title](24-server-capacity-realm-title.md) |
| Review the implemented SSH key + tunnel channel, or check what a server needs before it can be onboarded | [25-server-channel](25-server-channel.md) |
| Understand the admin-renewal payer exception as originally specified (the live payer matrix is the Docs/40 ladder) | [26-admin-renewal-payer-exception](26-admin-renewal-payer-exception.md) |
| Debug the slowness of the hourly `UpdateTrafficData` on a User Manager realm, filter sessions by date, clean up router sessions, or seed sessions without a PPP client | [27-user-manager-session-sync](27-user-manager-session-sync.md) |
| Change user groups or a group's wallet threshold | [28-pricing-groups](28-pricing-groups.md) |
| Change a purchase plan's axis model, the calculator contract, or the invoice quote snapshot | [29-pricing-plans](29-pricing-plans.md) |
| See how idea 1 was executed and reviewed (slices, findings, the open slice-3 remainder) | [30-idea-1-execution](30-idea-1-execution.md) |
| Touch the account switcher, the status badges, or the revival of a Deactivated account | [31-account-switcher-statuses-revival](31-account-switcher-statuses-revival.md) |
| Understand how user-facing errors travel (the two-level model, both transports, log levels) or add/verify an error message | [32-error-management](32-error-management.md) |
| Create, edit, validate or delete a pricing plan from the admin catalog, or use the calculator tester | [33-pricing-plan-admin-crud](33-pricing-plan-admin-crud.md) |
| List the pricing group's plans for the purchase flow, render the realm/plan card picker, drive the axis menus from a plan's bounds, or check the estimate/invoice/payment flow fixes | [34-renewal-plan-picker](34-renewal-plan-picker.md) |
| Show, take or store a money amount (the Toman unit standard, the hezar-toman users-list column) | [35-money-unit-standard](35-money-unit-standard.md) |
| Render the renewal form's axis rows (ribbon/spread buttons) or touch the choice-card styles | [36-renewal-axis-ui](36-renewal-axis-ui.md) |
| Add or read the burst rate (the calculator axis, the invoice/renewal columns, the User Manager limitation) | [37-combined-bandwidth-burst](37-combined-bandwidth-burst.md) |
| Execute a CoreUI-unification phase, touch a form/field pattern, a theme color or a table's chrome | [38-coreui-ui-unification](38-coreui-ui-unification.md) |
| Build, price, settle, monitor or display a first-auth plan (the flag, the deadline, the -fa profile twin, the activation read-back) | [39-first-auth-activation-deadline](39-first-auth-activation-deadline.md) |
| Gate a panel-user capability, change a user's type, attach/detach an owner, or resolve the payer of an on-behalf purchase | [40-user-type-ladder](40-user-type-ladder.md) |
| Base, set, clear or gate a new VPN username's prefix (the namespace root, the AllowNewAccount sales freeze, set-prefix) | [42-account-prefix](42-account-prefix.md) |
| Sync one account's usage on demand (the settlement's stacking input, the dashboard refresh button, the data-plane ability rule) | [43-on-demand-traffic-sync](43-on-demand-traffic-sync.md) |
| Buy a first account on behalf of another user (the renewal form's on-behalf new-account mode) | [44-onbehalf-first-purchase](44-onbehalf-first-purchase.md) |
| Fix the migration cohort's traffic history (the re-baseline command, the divergence alarm) | [46-migration-traffic-rebaseline](46-migration-traffic-rebaseline.md) |
| Build or restyle the searchable user picker, or theme the Material autocomplete panel | [47-user-picker](47-user-picker.md) |
| Touch the history page (its columns, the admin all-records endpoint, search, paging) | [48-history-admin-all-records](48-history-admin-all-records.md) |
| Validate a mobile number or the email/mobile pair, or make a field's validation feedback actually display | [49-form-validation-feedback](49-form-validation-feedback.md) |
| Change how renewals stack, which plan (current or end of queue) a reader needs, or the plan-state read model | [50-sequential-renewal](50-sequential-renewal.md) |
| Decide the product behavior for threshold-based renewals, customer receipts, admin approval/rejection, and account availability below the floor | [51-renewal-payment-scenarios](51-renewal-payment-scenarios.md) |
| Implement the technical design for the renewal/payment scenarios (wallet accounting, receipt transitions, settlement, cascade, sweep, API and tests) | [52-renewal-payment-technical-design](52-renewal-payment-technical-design.md) |
| Trace every wallet credit or debit, who starts it, and the stages until approval or rejection | [53-wallet-money-flows](53-wallet-money-flows.md) |
| Plan and track the finance implementation, D5 refunds and legacy counter cleanup | [54-renewal-payment-implementation-plan](54-renewal-payment-implementation-plan.md) |
| Execute Phase 0: production baseline, cohort upgrade rules, sweep preview | [55-finance-migration-baseline](55-finance-migration-baseline.md) |
| Execute finance Phase 1 (invoice status/outcome columns, thresholds, the boundary block, the outbox and its worker) | [56-finance-phase1-foundation](56-finance-phase1-foundation.md) |

## Related material outside `Docs/`

- `Archive/` — the frozen legacy notes (the former Architecture folder, moved 2026-12-18): the original DDD layer sketch (`structure.md`), the page-by-page external-resource analysis (`analyse.md`), the original backlog (`TODO.md` — frozen; its open items moved to the root `TODO.md`, the completed items of that root file to `Archive/todo-done.md`) and the first P2 payment note (`peyment-P2.md`). Read for provenance only.
- `TODO.md`, `IDEAS.md`, `README.md` — the owner's Persian backlog, ideas and original feature list.
- `Database/LocalDatabase/README.md` — the SQL install set, run order and guarded data migrations.
