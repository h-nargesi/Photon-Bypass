# 50 — Sequential renewal: one plan model for Radius and x-ui

> **خلاصه**: سند تصمیم معماری تمدید ترتیبی برای هر دو نوع سرور (Radius و x-ui)؛ تصمیم‌های مالک، طبقه‌بندی مصرف‌کنندگان `PlanState`، ایرادهای یافت‌شده، پرسش‌های باز و فازبندی. هنوز پیاده نشده است.

Status: **Spec — not implemented.** Decisions D1–D3 were taken by the owner on 2026-12-21;
everything in §6 is open. The design comes from the 2026-12-20 architecture session
(summarized in the root `planstate.md`).

## 1. Context

The two data-plane families model a plan in fundamentally different ways:

| Axis | Radius (User Manager / RadiusDesk) | x-ui |
|---|---|---|
| State model | Queue: one profile record per renewal on the server | One current state per client |
| Stacking | The server queues profiles; the next starts when the previous ends | No queue; the panel must merge |
| Usage accounting | Append-only sessions with start/stop | One resettable cumulative counter |
| History on the server | Kept, can be read back | None; lost unless the panel records it |
| Manual edits | Drift, reconcilable | Can destroy the usage truth (reset, restore, rebuild) |
| First-auth start | Native (`starts-when=first-auth`) | Not supported in this project (Docs/39 D9) |
| Bandwidth / burst | Native (profile limitation) | Weak or absent |
| Concurrent users | `shared-users` / `Simultaneous-Use` | `limitIp` (approximate) |

The core difference: **Radius keeps a queue, x-ui keeps a state.** Today the system applies
neither policy consistently:

- **The database merges time.** The settlement computes `Renewal.ExpirationDate` as
  `LaterOf(now, current_expiry) + days` (`PlanApplication` settlement, Docs/17 D16).
- **The Radius view carries traffic over regardless of expiry.** `TotalPlanState` builds the
  traffic bands from `SUM(TrafficLimit)` of every earlier renewal, so unused traffic of an
  expired renewal stays available.
- **x-ui merges both axes.** The push is `total = CumulativeTrafficLeft`,
  `expiry = ExpirationDate` (Docs/17 D16).
- **User Manager is natively sequential, but only partly.** Every renewal is assigned as its
  own `user-profile` row (`AccountRadiusSyncUserManagerService.SyncUserAndActive` →
  `AssignUserProfile`), and the router runs them in order. But `shared-users` is a user
  attribute (`CheckUser(account, renewal.SimultaneousUser)`), so the connection limit of the
  latest purchase applies immediately, not when its profile starts.

For a combined (time + traffic) plan, the date the panel shows and the date User Manager
enforces therefore differ, and the same purchase behaves differently on the two families.

## 2. Decisions

### D1 — The canonical stacking policy is sequential

Every data plane follows one domain policy: each purchase (a **grant**) starts when the
previous grant ends. Per-grant limits, first-auth and bandwidth stay separate. The merged view
(sum of remaining) is a projection that can always be derived from the sequential model; the
reverse is not possible. The policy lives in the domain, never in an adapter.

### D2 — A grant ends on its first exhausted axis; the other axis is forfeited

A combined grant ends when either its time or its traffic is exhausted, whichever comes first.
The remainder of the other axis is forfeited and does **not** carry over to the next grant.
This matches User Manager's native profile behaviour. An unlimited (NULL) axis never ends a
grant.

Example: 10 days and 0 GB are left, and a 30-day / 50 GB plan is bought. The current grant has
already ended by traffic, so the new grant starts now and runs 30 days (the merged policy would
have given 40 days).

### D3 — The dashboard shows the current grant, plus a queue summary

- The main widgets (remaining title, both progress bars) describe the **current grant**, with
  percentages against that grant's own limits, so they are always within 0–100.
- A summary line describes the queue: the number of queued grants and their total days and
  traffic.
- The end date of the whole queue is an **upper bound**, not a fixed date: a grant that ends
  early by traffic starts the next one early. It is displayed as such («حداکثر تا …»).

Showing only the merged state would repeat today's problem: the customer cannot tell which
limits (connections, bandwidth) apply right now.

## 3. Target model

```text
PlanGrant          (append-only, one row per purchase)
  Id, AccountId, InvoiceId, Seq
  Days?, TrafficBytes?, Connections, Bandwidth?, Burst?
  Activation: Absolute | FirstAuth(DeadlineDays)
  State: Queued | PendingActivation | Active | Consumed | Expired | Revoked
  StartAt?, EndAt?, TrafficUsed

UsageEvent         (append-only, idempotent by ExternalKey)
  AccountId, GrantId, Source(Session|CounterDelta), Bytes, At, ExternalKey UNIQUE

AccountEntitlement (materialized, exactly one row per account)
  CurrentGrantId, EffectiveExpiry, EffectiveTrafficLeft, Connections, Bandwidth
  TailEndAt, TailTrafficLeft          -- the end of the whole queue
  Version                              -- increments on every change

DataPlaneBinding   (one row per account × server)
  AccountId, ServerId, ExternalId, AppliedVersion
  CounterAnchor, LastPollAt            -- counter-based planes only
```

- **Timeline engine.** A pure domain function
  `Evaluate(grants, usage, now, policy) -> segments + current + tail` is the only place that
  decides which grant is active, its start and end, the remaining traffic, "not started" and
  "plan exhausted". Every reader (dashboard, warnings, purchase guards, estimate, server push)
  goes through it. It needs no database or VM, so every scenario becomes a table test.
- **`AccountEntitlement`** separates the two read models: `Current*` for the dashboard and the
  operational gates, `Tail*` for the warning and abandonment jobs. No recursive view serves both.
- **`DataPlaneBinding`** owns the counter anchor. A counter belongs to a client on one server,
  not to a purchase. Docs/17 D6 rejected the equivalent `ClientCounterState` as
  over-engineering for an unreleased product; with server moves and migrations it is the right
  long-term home.
- **Capability-based adapters.** Each adapter declares its abilities (`QueuesGrants`,
  `NativeFirstAuth`, `SessionAccounting`, `CounterReset`, `BandwidthLimit`, `OnDemandUsageRead`).
  Nothing above Infrastructure asks for a kind — the Docs/43 D4 rule, generalized.
- **Desired-state reconciler.** The reconciler builds a `DesiredClientState` (enabled, expiry,
  traffic quota, connections, bandwidth) from the entitlement and applies it idempotently:
  nothing to do while `AppliedVersion == Version`. A queue-capable server (User Manager) may get
  the whole queue as separate profiles; x-ui gets only the head and the next grant is pushed at
  the transition. Every server record is tagged with its grant id (as `photon-renewal:{id}`
  today). Side effects run after commit (`ApplyAfterCommit` / outbox); a failure is retried by
  the reconciler.
- **One usage shape.** Radius sessions and x-ui counter deltas both become `UsageEvent` rows
  (epoch detection stays as in Docs/17 D10). One writer attributes each event to the active
  grant and updates `AccountEntitlement` in the same transaction.
- **First-auth is a grant property.** A native server uses its own mechanism; another plane
  emulates it (push with the activation deadline, stamp `StartAt` on the first positive usage
  event, then push the real expiry).

```mermaid
flowchart LR
  Purchase["Purchase / settlement"] --> Grants["PlanGrant (append)"]
  Usage["Usage ingestion"] --> Events["UsageEvent"]
  Grants --> Engine["Timeline engine (pure)"]
  Events --> Engine
  Engine --> Ent["AccountEntitlement (Version++)"]
  Ent --> Rec["Reconciler"]
  Rec -->|"desired state"| AR["Radius adapter"]
  Rec -->|"desired state"| AX["x-ui adapter"]
  AR -->|"sessions"| Usage
  AX -->|"counter deltas"| Usage
```

## 4. Consumers of `PlanState` and what each really needs

`PlanState` returns one row per account: its latest renewal. Its limit columns belong to that
renewal, while its remaining columns are stacked over the whole queue (`ExpirationDate` from the
settlement, `TrafficLeft` from the cumulative bands or, for x-ui, from `IPlanUsageReader`).

**Current grant**

- `PlanApplication.BuildPlanState` — the dashboard (`plan-state`, `refresh-plan-state`).
- `VpnApplication.EnsureActivePlan` / `ConnectionApplication.EnsureActivePlan` — the
  "has an active plan" gate of credential and connection operations.
- `ServerManagementService.LoadActivePlans` / `GetPlanDemand` — server capacity and demand.
- `VpnAccountRepository.GetAccountsOverview` with `PlanStateBusiness.IsExhausted` — the account
  list, switcher and the «اتمام پلن» badge (plus a queued-grant count).

**Tail (end of the queue)**

- `PlanApplication.GetPlanInfo` — the renewal form prefill (the last purchase).
- `PlanPurchase.Quote` `State*` inputs in Estimate and Renewal (pending §6 Q11).
- `PlanApplication.EnsureNotPendingActivation` (pending §6 Q4).
- `AccountMonitoringService.NotifSendServices` — the finish-service warning fires for the end
  of the whole queue.
- `AccountMonitoringService.InactiveAbandonedUsers` — abandonment means no usable grant left.

**Removed under sequential stacking**

- The settlement stacking: `LaterOf`, `StackRemainingTraffic` and `Renewal.CumulativeTrafficLeft`.
  A new grant is appended to the queue; nothing is merged at purchase time.

**No plan data (ownership and status only)**

- `AccountRadiusSyncService.DeactivateInvalidRadiusUsers` — ownership is a `PlanState` row
  (Docs/17 D17); only `Status` and `RealmId` are read.
- `XuiTrafficRebaseline` — uses the view only to list a realm's accounts.

**Replaced**

- `PlanUsageReader` (the per-data-plane decision source, Docs/17 D14, Docs/46 D1) is replaced by
  `AccountEntitlement`.

## 5. Defects found in the current code

These are independent of the new model and can be fixed before it.

1. **Dashboard percentages can exceed 100.** `PlanStateEntity.TimeLeftPercent` divides the
   stacked `ExpirationDate − now` by the latest renewal's `TimeLimitInDays`;
   `TrafficLeftPercent` divides the stacked `TrafficLeft` by the latest `TrafficLimit`. The
   dashboard feeds both into `c-progress` and compares them to pick the risk color
   (`dashboard.component.ts` `getPlanInfoColor`), so the bar overflows and the color can be wrong.
2. **`EnsureActivePlan` never fires.** `PlanState` lists every VPN account, including one
   without a renewal (NULL plan columns). `GetPlanState(id) == null` therefore only means the
   account does not exist; the gate should test `RenewalId` (and, under this model, a usable
   current grant).
3. **The view's `TrafficLeft` is NULL while usage sits in an earlier band.** `TotalPlanState`
   joins `TrafficData` rows to a renewal only when their cumulative usage falls inside that
   renewal's band. While the account's usage has not yet reached the latest renewal's band (or
   there is no usage row at all), the latest row gets no match and `TrafficLeft` is NULL, which
   every reader treats as unlimited. This affects the planes that decide from the view
   (User Manager, RadiusDesk); x-ui reads the renewal columns.

## 6. Open questions

Each has a recommendation; none is decided.

| # | Question | Recommendation |
|---|---|---|
| Q1 | A fully unlimited grant never ends, so nothing queued behind it would start. | Refuse a purchase behind a fully unlimited grant, or make it replace the grant. |
| Q2 | Queue order and an optional "start now" (replace the current grant). | FIFO by settlement order; no "start now" in the first release. |
| Q3 | Per-grant connections and bandwidth change at the transition. | The reconciler applies them at the transition; on User Manager `shared-users` must be updated then (it is a user attribute). |
| Q4 | A first-auth grant behind another grant. | First-auth applies only to the head of the queue; a queued first-auth grant starts automatically at the transition. This lifts the «پلن شما هنوز شروع نشده» refusal (Docs/39 D5). |
| Q5 | Queue length cap. | A cap in days or grants, held in `ManagementOptions`. |
| Q6 | The x-ui traffic transition is only seen at the next poll (time transitions are predictable). | Accept the short gap, or poll near-end accounts faster. |
| Q7 | Who detects a transition: User Manager starts the next profile itself, x-ui relies on the panel. | The panel computes the transition from usage; the server state confirms it; a mismatch raises a drift alarm. Every `user-profile` row is tagged with its grant id. |
| Q8 | Realm switch (stale re-pick) with a queue. | The queued grants move with the account; the current grant moves with its remainder. |
| Q9 | A rejected receipt or debt today blocks the whole account (`Blocked`). | A not-yet-started grant can be revoked cleanly (`Revoked`); decide whether that replaces blocking for queued grants. |
| Q10 | Data migration: existing renewals are stored merged. | At cut-over, one carry-over grant per account with today's remainder (time to `ExpirationDate`, traffic `TrafficLeft`); earlier renewals become `Consumed`. |
| Q11 | The calculator's `State*` input: current grant or tail. | Tail — the new grant is appended after it. |
| Q12 | Notifying the start of the next grant. | Send an informational «پلن بعدی شما شروع شد»; the finish warning stays for the end of the whole queue. |

## 7. Phasing

1. **Timeline engine** as a pure domain function, with table tests for every scenario of §2 and §6.
2. **Shadow `AccountEntitlement`** computed beside the view, logging every divergence; no decision
   path changes until the divergence is zero or explained.
3. **Switch the read paths** following the §4 classification.
4. **Move the counter anchor** from `Renewal` to `DataPlaneBinding`.
5. **Desired-state reconciler and adapters** (capabilities, versioned idempotent apply).
6. **Data migration** (Q10).

Each phase lands as small themed commits, gets its own decision-record amendment here, and
updates the [Docs/18](18-test-coverage.md) §4 matrix when it adds tests.

## 8. References

- [Docs/17](17-xui-traffic.md) — x-ui traffic model, D6 anchor, D14 decision columns, D16 stacking.
- [Docs/29](29-pricing-plans.md) — plans, calculator and the invoice quote snapshot.
- [Docs/31](31-account-switcher-statuses-revival.md) — the derived status badge.
- [Docs/39](39-first-auth-activation-deadline.md) — first-auth plans and the activation read-back.
- [Docs/43](43-on-demand-traffic-sync.md) — the data-plane ability rule (D4).
- [Docs/46](46-migration-traffic-rebaseline.md) — `IPlanUsageReader` as the decision source.
- `Database/LocalDatabase/PlanState.sql`, `Database/LocalDatabase/TotalPlanState.sql`.
