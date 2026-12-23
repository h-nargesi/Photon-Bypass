# 50 — Sequential renewal: one plan model for Radius and x-ui

> **خلاصه**: سند تصمیم معماری تمدید ترتیبی برای هر دو نوع سرور (Radius و x-ui)؛ همه‌ی تصمیم‌های مالک (D1 تا D13)، طبقه‌بندی مصرف‌کنندگان `PlanState`، ایرادهای یافت‌شده و فازبندی. پرسش ۹ به جلسه‌ی مالی موکول شده و هنوز چیزی پیاده نشده است.

Status: **Execution — decisions closed (Q9 deferred to a finance session). Phases 1–5 landed
2026-12-23; phase 6, the phase-9 backfill, the phase-7 queue probe and the transition service
on 2026-12-24. Open: the head-only push on User Manager, the x-ui lookahead (phase 7), and
phase 8 (D5) after the finance session.** D1–D3 were
taken by the owner on 2026-12-21, D4–D13 on 2026-12-21/22. The design comes from the
2026-12-20 architecture session (summarized in the root `planstate.md`). While phases land,
`AGENTS.md` and the earlier decision records describe the current behaviour; each record this
document amends carries a forward pointer.

Execution decisions taken with the owner on 2026-12-23 (before phase 1):

- **Storage mapping** — evolve the existing tables: `Renewal` is the `PlanGrant` (new columns
  `State`/`StartAt`; queue order = `Id` per account), `TrafficData` stays the usage truth (no
  `UsageEvent` table — per-grant usage is derived by distributing the account total across the
  grants sequentially, the `TotalPlanState` band logic generalized). Only `AccountEntitlement`
  and `DataPlaneBinding` are new tables, so D11 becomes a state backfill instead of a data move.
- **RefundBasis** (D5) lands with phase 8, not earlier — no dead schema while D5 waits for the
  finance session.

**Phase 5 record (2026-12-23)** — the settlement appends grants and every reader went through
the timeline engine:

- `Renewal.State` (TINYINT NULL, guarded block): NULL = the legacy cohort, a set state marks
  sequential rows. The settlement writes `Queued` behind an unconsumed head (a pending
  first-auth head included — the Docs/39 D5 refusal is lifted per D8) or `Active` on a spent
  timeline.
- The merged answer survives **only as the projection on the new row** (ExpirationDate = the
  tail end, CumulativeTrafficLeft = the tail traffic) — `LaterOf`/`StackRemainingTraffic` are
  gone, the legacy push paths and the x-ui usage accounting keep receiving the merged lookahead
  unchanged, and the phase-7 reconciler retires the projection. A grant never starts before its
  purchase (the engine's `MaxOf` rule).
- D9: `ManagementOptions:MaxQueuedGrants` (default 3) refuses a full queue at issue
  («صف پلن‌های این حساب پر است…») and re-checks at settlement.
- Readers: the dashboard, the credential/connection gates, staleness (D10 — a remainder never
  forces a realm re-pick), the finish warning (D13 — the current grant finishing with an EMPTY
  queue, per-grant percents) and abandonment (no usable grant left) evaluate the timeline
  through `IAccountEntitlementService.EvaluateAccount`; the capacity check and the account list
  read the materialized rows (`GetAccountsOverview` gained the `HasUsablePlan` join — the
  materialized row wins, the view test is only the unmaterialized fallback — plus
  `QueuedCount`/`queuedCount` on the wire and the switcher badge).
- The dashboard answers the CURRENT grant (D3: its own remaining, percents against its own
  window/quota — always 0–100) plus the server-formatted queue summary line
  (`PlanStateModel.QueueTitle`).
- The shadow contract of phase 4 became the tail check: the engine's tail (the merged lookahead)
  must equal the decision source; the queue distributes the merged remaining across the grants
  (`MapFacts`).

**Phase 6 record (2026-12-24)** — the counter anchor moved off the purchase:

- `DataPlaneBinding` (identity `Id`, `UNIQUE(AccountId)`, FK cascade) carries the x-ui counter
  anchor (`CounterAnchor`), the poll time (`LastPollAt`) and `ServerId`. The renewal keeps only
  the usage truth (`TrafficUsed`, `LastActiveTime`) and the phase-5 projection columns.
- The D11 anchor phase shipped inside `DataPlaneBinding.sql`: an idempotent copy of each
  account's **latest** renewal anchor (`NOT EXISTS` guard). The deploy window needs care —
  the previous release keeps polling and pushing until it stops, so a copied binding can be
  stale or void by the time this release starts. `XuiTrafficAccounting.AnchorOf` resolves the
  anchor that governs each poll: the binding owns it, **except** a renewal the previous release
  polled after the copy (its columns are the fresher truth — a stale copy would charge that
  delta twice) and a purchase the previous release settled after the binding's last poll (its
  push reset the x-ui counter, so the anchor is void and the first poll charges everything
  since the reset). An anchor-less, never-polled binding is this release's own push reset and
  wins over any renewal column. The batch order on deploy therefore does not matter.
- Atomicity is unchanged: the binding rows are written in the collector's existing transaction
  (the repositories share the scoped `LocalDbContext`), so a traffic-write failure rolls the
  anchor back with everything else.
- No behaviour change is intended: delta accounting, epoch detection, server-change re-basing,
  the freshness window (`RefreshMinAgeSeconds`) and the sole-writer rule (Docs/43 D7) are the
  same code paths with the anchor arriving as a parameter.
- Verified by the real-database `DataPlaneBindingMigrationTest` (the copy takes the latest
  renewal only, re-running copies nothing, an account without an anchor gets no row, the
  repository round-trips) and by the x-ui unit tests re-pointed at the binding.
- **The VM tier** (Xui-Test panel + the real database, 2026-12-24): the first baseline run
  failed the four live-accounting tests — they still asserted the anchor on `Renewal` — and the
  real-database insert test caught a key without `[DatabaseGenerated(Identity)]` (the binding
  row could not be inserted at all). Both fixed; the targeted x-ui run is 30/30 (first poll
  anchors the binding to the live counter, delta between polls, epoch alarm and re-base after
  a manual reset, the push re-basing the binding). The one unrelated failure of the baseline
  (`XuiPanelTunnelTest.ConcurrentRequests_ShareOneSessionAndOneGeneration`, generation 2 under
  three concurrent VMs) passed in the targeted run: load, not a regression.

**Phase 7, step 1 — the queue probe (2026-12-24).** See D8: User Manager does not run assigned
profiles one after another, so the push carries the head only. The remaining phase-7 work, in
the order the probe suggests: the transition service (stamped `State`/`StartAt`, the queued
first-auth deadline counted from the actual end, the D13 notice) → the head-only push on User
Manager with D6's profile-level connection count → the x-ui lookahead and its boundary
corrections (D7) → retiring the merged projection.

**Phase 7, step 2 — the transition service (2026-12-24).** The timeline engine has derived
every transition since phase 5; nothing had persisted them. `GrantTransitionService` (hourly
in `JobInterval`, ahead of the entitlement pass) is the one writer that stamps what the engine
already knows, and it changed three things a reader can see:

- **Observed starts stop the slide.** A grant promoted by its predecessor's *traffic* end used
  to take `now` as its start at every evaluation — the engine can only date a traffic boundary
  at the moment it is seen — so its window slid forward hour by hour. The service stamps the
  promoted grant `Queued → Active` with the start it observed (`Renewal.StartAt`), and
  `MapFacts` hands that start to the engine as the observed fact. A grant never starts before
  its purchase; it starts when the head opens if that is later.
- **A queued first-auth grant's deadline counts from the real head-open moment** (D8). The
  settlement could only count it from the previous grant's predicted end; the deadline days are
  now snapshotted on the row (`Renewal.ActivationDeadlineDays`, NULL for ordinary grants and
  for first-auth grants settled before this step — none of those was ever queued), and the
  stamp moves the deadline back when the previous grant ended early.
- **The next-grant notice (D13).** An ordinary grant that starts tells its owner
  «پلن بعدی شما شروع شد» through the warning channel (`GrantNoticeService`: social first with
  the email fallback, the account's warning-channel opt-out, a History row per delivered
  notice). A *waiting* first-auth grant has not started — its notice belongs to its activation,
  which is **not wired yet** (see below).

Grants the timeline shows ended or expired are stamped `Consumed` / `Expired`. Legacy
NULL-state rows are never touched — a migrated grant keeps its marker. The write is
column-scoped (`RenewalRepository.StampGrants`: the state, a start not yet stamped, and a
deadline only while `ActivationDate IS NULL`), so the x-ui usage writer on the same row is
never overwritten, and the stamp is not clobbered by the activation job either. A run that
finds no transition writes nothing; a failed notice is logged, never retried into a duplicate.

Still open in phase 7: the head-only push on User Manager (the stamps now make it possible —
the service knows exactly when the head changed), D6's profile-level connection count, the x-ui
lookahead and its boundary corrections (D7), the first-auth grant's notice at activation, and
retiring the merged projection.

*The shape the head-only push takes (worked out for the next session, not decided by the
owner yet):*

- *Rule on the router: **at most one assignment per user — the head's profile**. A purchase
  that queues grants nothing on the router (only its profile row is prepared, so its promotion
  is instant); a purchase that becomes the head, and the transition that promotes a queued
  grant, reconcile the user to exactly one `user-profile` row. The reconcile is idempotent
  (keep the row that already carries the head's profile, remove the rest, assign when missing)
  and needs no grant-to-row identity.*
- *The legacy cohort is the exception that proves the rule: a migrated head's stacked limits
  **are** the sum of its component purchases' assignments (the rows the D11 backfill marks
  `Consumed` on the panel), so those assignment rows are left alone while the legacy head is
  current. They are all expired on the router by the time the panel's head ends (each profile
  ends at assignment + validity, the stacked end at `LaterOf(now, old end) + days` — never
  earlier), so the first promotion behind a legacy head may remove them safely.*
- *The connection count then has one carrier at a time: the user-level `shared-users` set when
  the head is assigned. That satisfies D6's intent (queued grants may differ) without the
  `-u{n}` profile twins — **an owner decision to confirm or to keep D6 as written**.*
- *x-ui needs nothing in this slice: its push already sends the merged tail (the lookahead of
  D7); only the boundary corrections and the minute-level time job remain.


## 1. Context

The two data-plane families model a plan in fundamentally different ways:

| Axis | Radius (User Manager / RadiusDesk) | x-ui |
|---|---|---|
| State model | One profile record per renewal on the server | One current state per client |
| Stacking | Unverified whether the router queues assigned profiles (D8 probe) | No queue; the panel must merge |
| Usage accounting | Append-only sessions with start/stop | One resettable cumulative counter |
| History on the server | Kept, can be read back | None; lost unless the panel records it |
| Manual edits | Drift, reconcilable | Can destroy the usage truth (reset, restore, rebuild) |
| First-auth start | `starts-when=first-auth`, but it never starts on 7.20.6 (Docs/39 D10) | Refused in this project (Docs/39 D9) |
| Bandwidth / burst | Native (profile limitation) | Not enforced |
| Concurrent users | `shared-users`, or per profile with `override-shared-users` | `limitIp` (approximate) |

The core difference: **Radius keeps a record per renewal, x-ui keeps one state.** Today the
system applies neither policy consistently:

- **The database merges time.** The settlement computes `Renewal.ExpirationDate` as
  `LaterOf(now, current_expiry) + days` (`PlanApplication` settlement, Docs/17 D16).
- **The Radius view carries traffic over regardless of expiry.** `TotalPlanState` builds the
  traffic bands from `SUM(TrafficLimit)` of every earlier renewal, so unused traffic of an
  expired renewal stays available.
- **x-ui merges both axes.** The push is `total = CumulativeTrafficLeft`,
  `expiry = ExpirationDate` (Docs/17 D16).
- **User Manager is per renewal, but only partly.** Every renewal is assigned as its own
  `user-profile` row (`AccountRadiusSyncUserManagerService.SyncUserAndActive` →
  `AssignUserProfile`). Whether the router then runs assigned profiles one after another, or
  starts each one at assignment, has **never been probed** in this project; the only verified
  fact is that a first-auth profile stays `waiting` / `not-yet-running` on 7.20.6 even after a
  full session (Docs/39 D10). `shared-users` is a user attribute
  (`CheckUser(account, renewal.SimultaneousUser)`), so the connection limit of the latest
  purchase applies immediately, not when its profile starts.

For a combined (time + traffic) plan, the date the panel shows and the date User Manager
enforces therefore differ, and the same purchase behaves differently on the two families.

### The unbounded-expiry defect of the merged policy

This is a production defect today and one of the motivations for D2. The settlement stacks time
and traffic independently (`LaterOf(now, expiry) + days` plus `StackRemainingTraffic`), and x-ui
enforces that sum (Docs/17 D16).

- **Example:** buy 40 GB / 60 d; at day 15, 35 GB is used; buy the same plan again. The new
  state is 45 GB / 105 d. Repeating it adds about 45 days per cycle, without bound.
- **The same sequence under D2:** grant 1 ends when its 40 GB runs out (around day 17), and its
  remaining 43 days are forfeited. Grant 2 starts then and ends by day 77 at the latest. Expiry
  can never exceed the current grant's start plus the queued grants' days, and D9 caps the queue.
- **On x-ui (D7):** the lookahead push sends 45 GB with an expiry of day 120; the
  traffic-boundary correction pulls the expiry back to day 77 at the next poll.
- **Not only x-ui:** `Renewal.ExpirationDate` is merged in the database for every plane, so the
  finish warning and the abandonment job read the inflated date as well.
- **Owner decision (2026-12-22):** no interim fix on the current code. The defect is closed by
  the sequential implementation (D2, D7).

## 2. Decisions

### D1 — The canonical stacking policy is sequential

Every data plane follows one domain policy: each purchase (a **grant**) starts when the
previous grant ends. Per-grant limits, first-auth and bandwidth stay separate. The merged view
(sum of remaining) is a projection that can always be derived from the sequential model; the
reverse is not possible. The policy lives in the domain, never in an adapter. Storage is always
one row per purchase, each with its own payment record.

### D2 — A grant ends on its first exhausted axis; the other axis is forfeited

A combined grant ends when either its time or its traffic is exhausted, whichever comes first.
The remainder of the other axis is forfeited and does **not** carry over to the next grant.
An unlimited (NULL) axis never ends a grant.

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

### D4 — No fully unlimited grant

A grant with neither a time nor a traffic limit would never end, so nothing queued behind it
could start. `PriceCalculator.EnsureValid` rejects a quote with
`Days == null && TrafficBytes == null` («پلن باید زمان یا ترافیک محدود داشته باشد!»). The admin plan save
and the calculator tester inherit the check through the same path. Production has no such rows,
so no data clean-up is needed. *Implemented 2026-12-23 (phase 2).*

### D5 — Grants are immutable; cancellation with refund

- **Changing a plan** (connections or any other axis) means cancel and buy again. Both the
  current grant and the queued grants can be cancelled.
- **Refund amount.** A queued grant is refunded in full. The current grant is refunded for its
  unused share. Both are based on the amount actually paid (read through `Renewal.WalletDebit`),
  never on today's price.
- **Proration basis.** A new plan setting `RefundBasis` chosen by the admin: `Time` (used time /
  total time), `Traffic` (used traffic / total traffic) or `Max` (the larger of the two used
  fractions). It is snapshotted on the invoice quote like `StartsOnFirstAuth`, so a later plan
  edit never changes the refund of an earlier purchase. If the basis axis is unlimited for that
  grant, the other axis is used.
- **Destination.** The refund is a wallet credit to **the payer of that grant**, not to the
  actor who cancels (a manager who paid for a dependent gets the money back). When the payer is
  in debt the credit goes through `IDebtCascadeService`.
- **Who can cancel.** Any actor allowed to purchase for the target (the Docs/40 matrix).
- **Fee.** Cancelling the **current** grant deducts a percent fee held in `ManagementOptions`,
  default 0. A queued grant is refunded without a fee.
- **Usage freshness.** The usage is synced on demand right before the proration, fail-closed on
  `Busy` or a failed read (the Docs/43 settlement pattern). User Manager has no on-demand
  refresh yet, so its proration reads the periodic data.
- **Effect on the servers.** Cancelling the current grant starts the next grant immediately, or
  disables the client when the queue is empty.
- **Migrated grants** (D11) are not refundable; compensation is a manual admin wallet adjustment.
- The financial details beyond these rules belong to the finance session (Q9).

### D6 — Per-grant connection count

- **User Manager.** The profile carries the connection count: the name gains a `-u{n}` segment
  and the profile sets `override-shared-users` (`ProfileModel.OverrideSharedUsers` already
  exists), e.g. `profile-u3-tr50G-ex30d-sp4M-fa`. This amends the Docs/37 D3 and Docs/39 D4
  naming. The user-level `shared-users` stops mattering, so queued grants may have different
  connection counts.
  *Probed 2026-12-24 (RouterOS 7.20.6, `UserManagerQueueProbeTest`): the user-level
  `shared-users` answers the **latest** purchase — two purchases with 1 and 2 connections leave
  `shared-users=2`. A per-grant count therefore cannot ride the user row; the profile-level
  override is the only carrier.*
- **x-ui.** `limitIp` is set in the transition push (D7). Bandwidth is not enforced on x-ui and
  stays that way.

### D7 — x-ui lookahead push

- **The run.** Consecutive grants with the same `limitIp` are pushed to x-ui as one combined
  allowance (total traffic and the predicted end of the run). Storage stays per grant (D1).
- **Corrections.** At each grant boundary inside the run the panel sends a correction that only
  ever **reduces** the allowance, so the client is never disabled and D2 stays exact:
  - **Time boundary** (predictable): a minute-level job resets the counter and sets the next
    grant's traffic share, forfeiting the leftover.
  - **Traffic boundary** (seen at the next poll): the panel pulls the expiry forward to
    "now + the next grant's days".
- **A change of `limitIp`** ends the run: x-ui disables the client at the run's end and the next
  poll pushes the next grant. A gap of up to `XuiTrafficOptions:IntervalSeconds` (300 s,
  unchanged) is accepted (Q6).

### D8 — Transitions and the queued first-auth grant

- **Authority.** The timeline engine predicts every transition. An observed start overrides the
  prediction: the router's `end-time` of the exact assignment row, else the earliest session
  after the grant reached the head (the Docs/39 D13 sources).
- **Queued first-auth grant.** When the previous grant **actually** ends (possibly early, by
  traffic), the first-auth grant reaches the head and waits for its first session; its
  activation deadline counts from that moment. If the deadline passes unused, the grant becomes
  `Expired` and the next grant starts; with an empty queue the account enters the Docs/39 D6
  lifecycle.
- **Queued ordinary grant.** Starts automatically when the previous grant ends.
- **Lifted refusal.** The Docs/39 D5 refusal («پلن شما هنوز شروع نشده») is lifted: a purchase
  on a pending activation is queued behind it.
- **User Manager push — the head only (probed).** The decision was: the whole queue as separate
  profiles only if a VM probe confirms that User Manager runs assigned profiles one after
  another. **It does not.** The D8 queue probe (`UserManagerQueueProbeTest`, Mikrotik-Base,
  RouterOS 7.20.6, 2026-12-24) assigned two ordinary profiles to one user through the production
  `SyncUserAndActive` path: both rows are `running` at assignment, each ending at assignment +
  its own validity (30d and 10d differ by exactly 20 days); the session lifecycle moves neither
  row. A pushed queued grant would burn its validity while it waits. So `QueuesGrants` is false
  for User Manager and the push carries **the head only**: a queued grant is not assigned until
  the previous grant ends. That also settles the grant-to-row identity risk (VM04 rejects
  `comment`, Docs/39 D13): with at most one assignment per user there is nothing to tell apart.
  *Still open — the push itself.* Until the transition service and the head-only push land,
  every settled purchase keeps assigning its own profile (the pre-existing behaviour), so on a
  User Manager realm a queued grant's clock runs on the router while the panel lists it as
  queued.
- **x-ui first-auth.** Stays refused (Docs/39 D9 unchanged).

*Landed 2026-12-24 (the transition service):* the stamped transitions (`Queued → Active` with
`Renewal.StartAt`, `→ Consumed`/`Expired`), the observed start as the engine's fact, and the
queued first-auth deadline counted from the actual head-open moment (`Renewal.ActivationDeadlineDays`).
*Open:* the head-only push itself, the x-ui first-auth transitions, and the notice of a
first-auth grant at its activation.

### D9 — Queue cap

A `ManagementOptions` cap on the number of queued grants per account, default 3.

### D10 — Realm re-pick only when nothing is left

The realm re-pick (Docs/22 D6) is required only when the account is inactive for
`RealmReassignInactivityDays` **and** has no unconsumed grant (the current grant is spent and
the queue is empty). A remainder therefore never has to move between realms: the Docs/17 D16
item 3 transfer becomes obsolete. Operator-driven realm migration (retiring a server) is out of
scope.

### D11 — Migration

Production has no queued and no fully unlimited plans, but the latest renewal of an account can
still hold **stacked** values (a renewal bought on day 25 of 30 stores day 60 and the carried
traffic). One guarded, idempotent SQL block, following the repository convention:

- **Current grant.** Each account's latest renewal becomes its current grant with its stacked
  limits: the stored `ExpirationDate`, and as traffic quota `CumulativeTrafficLeft` (x-ui) or the
  view's band end (Radius). Usage is untouched.
- **Earlier renewals** are marked `Consumed`.
- **A pending first-auth renewal** stays pending with its deadline.
- **Counter anchor.** `LastSeenCounter` / `LastPollTime` are copied to `DataPlaneBinding` in the
  anchor phase.
- **User Manager profiles** are not re-pushed; the `-u{n}` names appear at the next transition.
- **Refund.** Migrated grants are not refundable (D5).

*Implemented 2026-12-24 (phase 9, before the phase-7 adapters — it depends on nothing in them).
Two decisions from the implementation:*

- *The **marker of a migrated grant is its NULL state**. The backfill (`Renewal.sql`, guarded,
  idempotent) marks every earlier legacy row `Consumed` and leaves the account's latest NULL
  row NULL on purpose: `Renewal.State IS NULL` now means exactly "a grant bought under the
  merged policy, whose limits are the stacked `ExpirationDate`/`CumulativeTrafficLeft`" — never
  refundable (D5), and the one shape the timeline maps with `LegacyStacked`. A separate flag
  column would have been dead weight.*
- *A terminal row (consumed, expired, revoked) never re-enters the timeline: `MapFacts` admits
  only `Queued`/`Active` sequential rows. Mapped by its own limits, a consumed row with most of
  its quota apparently left would have come back ahead of the real head.*
- *The anchor copy of this migration shipped with phase 6 (`DataPlaneBinding.sql`).*

*Verified by the real-database `RenewalCohortBackfillTest`: four account shapes (three stacked
purchases, a pending first-auth head, a legacy head with a sequential grant behind it, a single
purchase), the timeline identical before and after — heads, queues, tails, segment counts —
and a second run that changes nothing.*

### D12 — The `State*` calculator inputs are removed

`StateUsers`, `StateDays`, `StateTrafficBytes`, `StateBandwidth` and `StateBandwidthBurst` leave
`PlanCalcInput` / `PlanQuote`, `PlanPurchase.Quote`, the admin tester models
(`PricingPlanModels`, `PricingPlanApplication`) and the frontend tester fields. Pricing then no
longer reads `PlanState`. This is a breaking change of the script contract: before the removal a
query on `PricingPlan.CalculatorCode` must find any script that uses `input.State` (the website
script does not). Amends Docs/29, Docs/34 D3 and Docs/37 D8.

*Implemented 2026-12-23 (phase 2).* Notes from the implementation: `PlanQuote` never carried the
`State*` members — only `PlanCalcInput` did; the `state` parameter left `IPlanPurchase.Quote`
together with the inputs. The website seed script never read them (pinned by
`PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource`); the `input.State` query on the
**production** `PricingPlan.CalculatorCode` remains an operator check to run before this release
is deployed.

### D13 — Next-grant notice

When a queued grant starts, the owner gets «پلن بعدی شما شروع شد» through the warning channel
(social first, then email — the `NotifSendServices` dispatch) plus a History row. The
finish-service warning stays for the end of the whole queue.

*Implemented 2026-12-24 for ordinary grants* (`GrantNoticeService`, called by the transition
service when it stamps a grant `Queued → Active`; `NextGrantStarted` on the email and social
contracts). A waiting first-auth grant has not started — its notice belongs to the moment its
activation is observed, which is not wired yet.

### Q9 — Deferred

How a rejected receipt or a debt treats a queued grant (revoke it, or block the account) belongs
to a finance session, together with the financial details of cancellation. Until then today's
behaviour holds: a rejected receipt blocks the whole account (Docs/15).

## 3. Target model

```text
PlanGrant          (append-only, one row per purchase)
  Id, AccountId, InvoiceId, Seq
  Days?, TrafficBytes?, Connections, Bandwidth?, Burst?
  Activation: Absolute | FirstAuth(DeadlineDays)
  RefundBasis: Time | Traffic | Max        -- quote snapshot (D5)
  State: Queued | PendingActivation | Active | Consumed | Expired | Revoked
  StartAt?, EndAt?, TrafficUsed
  -- mapped onto Renewal (the storage decision): State (PendingActivation is derived from
  --    FirstAuth + a NULL ActivationDate, never stored), StartAt (observed by the transition
  --    service), EndAt = ExpirationDate, TrafficUsed, and the first-auth deadline days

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
  `Evaluate(grants, usage, observed_starts, now) -> segments + current + tail` is the only place
  that decides which grant is active, its start and end, the remaining traffic, "not started"
  and "plan exhausted". Every reader (dashboard, warnings, purchase guards, estimate, server
  push) goes through it. It needs no database or VM, so every scenario becomes a table test.
  *Implemented 2026-12-23 (phase 3) as `Backend/Domain/Plan/Timeline/PlanTimeline.cs` with 22
  table tests (`PlanTimelineTest`). Storage mapping note: per-grant usage is a fact the caller
  supplies (the head's data-plane reader); the engine chains starts/ends, classifies
  exhaustion and builds the queue summary.*
- **`AccountEntitlement`** separates the two read models: `Current*` for the dashboard and the
  operational gates, `Tail*` for the warning and abandonment jobs. No recursive view serves both.
  *Implemented 2026-12-23 (phase 4, shadow): the table + repository + the hourly materializer
  (`AccountEntitlementService`, wired into `JobInterval`) write one row per account beside the
  `PlanState` view; no reader consumes it yet. The legacy cohort head mapping follows D11 — the
  engine's current-grant answer equals the decision source by construction, a Warning-level
  divergence is a mapping bug, and an ended grant the source still reports is the explained
  merged-policy residue. Queue-summary columns (D3) ride the table for the phase-5 read switch.*
- **`DataPlaneBinding`** owns the counter anchor. A counter belongs to a client on one server,
  not to a purchase. Docs/17 D6 rejected the equivalent `ClientCounterState` as
  over-engineering for an unreleased product; with server moves and migrations it is the right
  long-term home.
  *Implemented 2026-12-24 (phase 6): one row per account (`UNIQUE(AccountId)` — a realm move
  re-bases the anchor through the existing server-change path, so no AccountId×ServerId key is
  needed) carrying `CounterAnchor`/`LastPollAt`/`ServerId`. `XuiTrafficAccounting.Compute`
  takes the anchor and the poll time as parameters; `XuiTrafficSync` reads and writes them on
  the binding inside the same transaction as the traffic rows and the renewal's usage columns;
  `SyncUserAndActive` re-bases the binding on a push; `PlanUsageReader` reads the binding for
  the "authoritative renewal columns" signal. The script's second batch is the D11 anchor
  copy (latest renewal per account, `NOT EXISTS` guard); `XuiTrafficAccounting.AnchorOf`
  rules the deploy window (the phase-6 record below). `ExternalId`/`AppliedVersion` land
  with the phase-7 reconciler. The two `Renewal` anchor columns stay readable as the
  transitional source for one release, then are dropped (root `TODO.md`).*
- **Capability-based adapters.** Each adapter declares its abilities (`QueuesGrants`,
  `NativeFirstAuth`, `SessionAccounting`, `CounterReset`, `BandwidthLimit`, `OnDemandUsageRead`).
  Nothing above Infrastructure asks for a kind — the Docs/43 D4 rule, generalized.
  `QueuesGrants` is set for User Manager only after the D8 probe.
- **Desired-state reconciler.** The reconciler builds a `DesiredClientState` (enabled, expiry,
  traffic quota, connections, bandwidth) from the entitlement and applies it idempotently:
  nothing to do while `AppliedVersion == Version`. User Manager gets the head or the whole queue
  (D8); x-ui gets the lookahead run (D7). Side effects run after commit (`ApplyAfterCommit` /
  outbox); a failure is retried by the reconciler.
- **One usage shape.** Radius sessions and x-ui counter deltas both become `UsageEvent` rows
  (epoch detection stays as in Docs/17 D10). One writer attributes each event to the active
  grant and updates `AccountEntitlement` in the same transaction.
- **First-auth is a grant property** whose start is observed, never assumed (D8).

```mermaid
flowchart LR
  Purchase["Purchase / settlement"] --> Grants["PlanGrant (append)"]
  Usage["Usage ingestion"] --> Events["UsageEvent"]
  Grants --> Engine["Timeline engine (pure)"]
  Events --> Engine
  Engine --> Ent["AccountEntitlement (Version++)"]
  Ent --> Rec["Reconciler"]
  Rec -->|"desired state"| AR["Radius adapter"]
  Rec -->|"lookahead run"| AX["x-ui adapter"]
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
- `AccountMonitoringService.NotifSendServices` — the finish-service warning fires for the end
  of the whole queue.
- `AccountMonitoringService.InactiveAbandonedUsers` — abandonment means no usable grant left.
- `PlanApplication.LoadStaleness` / the realm re-pick gate — "has an unconsumed grant" (D10).

**Removed**

- The settlement stacking: `LaterOf`, `StackRemainingTraffic` and `Renewal.CumulativeTrafficLeft`.
  A new grant is appended to the queue; nothing is merged at purchase time.
- `PlanPurchase.Quote` `State*` inputs (D12).
- `PlanApplication.EnsureNotPendingActivation` (D8 lifts the refusal).

**No plan data (ownership and status only)**

- `AccountRadiusSyncService.DeactivateInvalidRadiusUsers` — ownership is a `PlanState` row
  (Docs/17 D17); only `Status` and `RealmId` are read.
- `XuiTrafficRebaseline` — uses the view only to list a realm's accounts.

**Replaced**

- `PlanUsageReader` (the per-data-plane decision source, Docs/17 D14, Docs/46 D1) is replaced by
  `AccountEntitlement`.

## 5. Defects found in the current code

These are independent of the new model and can be fixed before it. **All three were fixed on
2026-12-23 (execution phase 1).**

1. **Dashboard percentages can exceed 100.** `PlanStateEntity.TimeLeftPercent` divides the
   stacked `ExpirationDate − now` by the latest renewal's `TimeLimitInDays`;
   `TrafficLeftPercent` divides the stacked `TrafficLeft` by the latest `TrafficLimit`. The
   dashboard feeds both into `c-progress` and compares them to pick the risk color
   (`dashboard.component.ts` `getPlanInfoColor`), so the bar overflows and the color can be wrong.
   *Fix: both percents clamp into 0..100 at the entity (stacked numerator, own-axis
   denominator — the honest merged-policy reading until the sequential model replaces the
   formula).*
2. **`EnsureActivePlan` never fires.** `PlanState` lists every VPN account, including one
   without a renewal (NULL plan columns). `GetPlanState(id) == null` therefore only means the
   account does not exist; the gate should test `RenewalId` (and, under this model, a usable
   current grant).
   *Fix: the `VpnApplication` (both `EnsureActivePlan` and the `LoadConfigContext` twin) and
   `ConnectionApplication` gates test `plan?.RenewalId is null`; the unit mocks now carry
   `RenewalId` so they mirror the view.*
3. **The view's `TrafficLeft` is NULL while usage sits in an earlier band.** `TotalPlanState`
   joins `TrafficData` rows to a renewal only when their cumulative usage falls inside that
   renewal's band. While the account's usage has not yet reached the latest renewal's band (or
   there is no usage row at all), the latest row gets no match and `TrafficLeft` is NULL, which
   every reader treats as unlimited. This affects the planes that decide from the view
   (User Manager, RadiusDesk); x-ui reads the renewal columns.
   *Fix: the account's newest usage row also joins the latest renewal, so its `TrafficLeft` is
   the stacked band end minus the real total usage (a NULL `TrafficLimit` still reads
   unlimited); older renewals keep the per-band value. Real-database regression test sits in
   `AccountRepositoryTest`.*

The unbounded-expiry defect (§1) is deliberately **not** in this list: the owner chose to close
it with the sequential implementation only.

## 6. Closed questions

| # | Question | Outcome |
|---|---|---|
| Q1 | A fully unlimited grant blocks the queue. | D4 — such a quote is rejected. |
| Q2 | Queue order and "start now". | FIFO; no "start now" — cancel and rebuy instead (D5). |
| Q3 | Per-grant connections and bandwidth at the transition. | D6 (per-profile `override-shared-users`; `limitIp` in the push) and D7. |
| Q4 | A first-auth grant behind another grant. | D8 — waits at the head; deadline from the actual end of the previous grant. |
| Q5 | Queue length cap. | D9 — count cap, default 3. |
| Q6 | The x-ui transition gap. | Accepted up to the poll interval (300 s) on a `limitIp` change (D7). |
| Q7 | Who detects a transition. | D8 — the engine predicts, an observed start overrides. |
| Q8 | Realm switch with a queue. | D10 — re-pick only when nothing is left. |
| Q9 | Rejected receipt versus a queued grant. | Deferred to a finance session; today's blocking holds. |
| Q10 | Data migration. | D11. |
| Q11 | The calculator's `State*` inputs. | D12 — removed. |
| Q12 | Notice of the next grant. | D13. |

## 7. Phasing

1. **Quick fixes** of §5.
2. **D12** — remove the `State*` calculator inputs (independent of the rest).
3. **Timeline engine** as a pure domain function, with table tests for every scenario of §2.
4. **Shadow `AccountEntitlement`** computed beside the view, logging every divergence; no decision
   path changes until the divergence is zero or explained.
5. **Switch the read paths** following the §4 classification.
6. **Move the counter anchor** from `Renewal` to `DataPlaneBinding`.
7. **User Manager queue probe** on the test VM, then the **desired-state reconciler and adapters**
   (D6–D8, capabilities, versioned idempotent apply).
8. **D5 cancellation and refund**, after the Q9 finance session.
9. **D11 migration.**

Each phase lands as small themed commits, gets its own amendment here, and updates the
[Docs/18](18-test-coverage.md) §4 matrix when it adds tests. `AGENTS.md` conventions change only
with the phase that changes the behaviour they describe.

## 8. References

- [Docs/15](15-payment-p2.md) — receipt review and the debt cascade (Q9).
- [Docs/17](17-xui-traffic.md) — x-ui traffic model, D6 anchor, D14 decision columns, D16 stacking.
- [Docs/22](22-panel-user-vpn-split.md) — D6 realm re-pick (amended by D10).
- [Docs/29](29-pricing-plans.md) — plans, calculator and the invoice quote snapshot.
- [Docs/31](31-account-switcher-statuses-revival.md) — the derived status badge.
- [Docs/37](37-combined-bandwidth-burst.md) — User Manager profile naming (amended by D6).
- [Docs/39](39-first-auth-activation-deadline.md) — first-auth plans, the probe (D10), the read-back (D13).
- [Docs/40](40-user-type-ladder.md) — the purchase matrix that also gates cancellation (D5).
- [Docs/43](43-on-demand-traffic-sync.md) — the data-plane ability rule (D4) and the fail-closed sync.
- [Docs/46](46-migration-traffic-rebaseline.md) — `IPlanUsageReader` as the decision source.
- `Database/LocalDatabase/PlanState.sql`, `Database/LocalDatabase/TotalPlanState.sql`.
