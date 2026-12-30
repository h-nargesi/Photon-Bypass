# 50 — Sequential renewal: one plan model for Radius and x-ui

> **خلاصه**: سند تصمیم معماری تمدید ترتیبی برای هر دو نوع سرور (Radius و x-ui)؛ همه‌ی تصمیم‌های مالک (D1 تا D13، با اصلاحیه‌های ۲۰۲۶-۱۲-۲۶ برای D2، D6، D7 و D8)، طبقه‌بندی مصرف‌کنندگان `PlanState`، ایرادهای یافت‌شده و فازبندی. فازهای ۱ تا ۷ و ۹ پیاده شده‌اند؛ پرسش ۹ در ۲۰۲۶-۱۲-۲۸ بسته شد؛ لغو و عودت (D5) هنوز باز است (§۹).

Status: **Execution — phases 1–7 and 9 implemented (2026-12-23 … 2026-12-26). Q9 closed
2026-12-28 (Docs/51 §4). Open: phase 8 (D5 grant revoke and refund) — see §9.**
D1–D3 were taken by the owner on 2026-12-21, D4–D13 on 2026-12-21/22. On 2026-12-26 the
owner simplified the remaining phase-7 decisions: D7 (the x-ui lookahead) is replaced by a
panel-driven transition without a counter reset, D8's push rule gained the first-auth
exception and the per-grant `AppliedAt` marker, and D6 is settled as written (the
`-u{n}` profile segment with `override-shared-users`). The design comes from the
2026-12-20 architecture session. While phases land, `AGENTS.md` and the earlier decision
records describe the current behaviour; each record this document amends carries a forward
pointer.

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
the order the probe suggested: the transition service (stamped `State`/`StartAt`, the queued
first-auth deadline counted from the actual end, the D13 notice) → the head-only push on User
Manager with D6's profile-level connection count → the x-ui transition (D7) → retiring the
merged projection. All of it landed on 2026-12-26 (steps 3–6 below).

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

**Phase 7, steps 3–6 (2026-12-26)** — the owner simplified the remaining decisions (see the
amendments under D2, D6, D7 and D8) and the rest of phase 7 landed:

- **Three defects of the queued first-auth path, fixed first.** (1) The activation read-back
  took the account's *latest* renewal as its candidate, so a pending first-auth head with a
  grant queued behind it was never stamped activated, and a queued first-auth grant that was
  the latest row was activated by the head's sessions. The candidate is now the pending
  first-auth **head** (`State = Active` or the legacy NULL row), the session floor is
  `COALESCE(StartAt, Created)`, and the correction re-reads the row by its id. (2) The engine
  let a stamped `StartAt` win over `ActivationDate`; for a first-auth grant promoted from the
  queue that start is the moment it reached the head, so its window began before its first
  connection. An activated first-auth grant now starts at its `ActivationDate`. (3)
  `StampGrants` is conditional on the row's previous state and returns the ids it actually
  changed, so two stampers (the hourly job and the 300-second x-ui collector) never notify
  the same start twice.
- **Per-grant usage offset.** `Renewal.UsageAtStart` is the account's cumulative usage when
  the grant started; a sequential grant's usage is the account total minus that offset. The
  transition service stamps it at promotion (the previous grant's offset plus its quota,
  capped at the current total, so a forfeited or overshot remainder never reaches the next
  grant); a purchase that becomes the head at once stamps the current total. The legacy head
  keeps the `LegacyStacked` mapping. This also closes the Radius band leak: `TotalPlanState`
  summed the quotas of every earlier renewal regardless of state, so traffic D2 forfeits
  stayed available in the panel's reading.
- **The push rule and `Renewal.AppliedAt`** (D8 as amended): one rule, evaluated at
  settlement and after every transition run — a live grant without `AppliedAt` is pushed
  when it is the head, or when it is first-auth and every grant ahead of it is applied. A
  first-auth grant left behind is therefore pushed by the same run that applies the grant
  ahead of it, and a failed push is retried by the next run. User Manager assignments of a
  grant the panel shows ended are removed (on RouterOS versions where a first-auth profile
  never leaves `waiting`, the router alone would keep answering).
- **D6 as written**: every User Manager profile carries `-u{n}` (`-u0` = unlimited) and
  `override-shared-users`; `CheckUser` writes the user-level `shared-users` only when it
  creates the user, so the legacy cohort's rows (assigned before this release, without an
  override) keep the limit of the legacy head.
- **x-ui without a reset** (D7 replaced): the push sets `total = live counter + the current
  grant's remaining`, overrides `expiryTime` with the grant's own end and sets `limitIp`
  from the grant. The counter is never reset, so the anchor is never voided by a push. The
  x-ui transition runs inside the 300-second collector, after the poll and under the realm
  token, so a boundary costs at most one poll interval.
- **The merged projection is retired**: the settlement no longer writes the tail into the
  new row's `ExpirationDate` / `CumulativeTrafficLeft`; the readers derive usage and expiry
  from the timeline. `ExpirationDate` keeps one meaning per row: the activation deadline of
  a pending first-auth grant, the real expiry once it is activated.
- **Migration**: production holds no queued grant. The guarded block backfills
  `AppliedAt = Created` for every non-terminal row (the previous release pushed every
  purchase at settlement) and `UsageAtStart` for sequential heads so that their current
  remaining is preserved.

The first-auth activation notice was dropped from the open list by the owner (2026-12-26):
D13 covers ordinary grants only.


## 1. Context

The two data-plane families model a plan in fundamentally different ways:

| Axis | Radius (User Manager / RadiusDesk) | x-ui |
|---|---|---|
| State model | One profile record per renewal on the server | One current state per client |
| Stacking | Probed (D8): the router runs assigned profiles concurrently, so the panel pushes the head only | No queue; the panel pushes the current grant only (D7 as amended) |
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
- **On x-ui (D7 as amended 2026-12-26):** the push carries the current grant only — 5 GB
  left with an expiry of day 60; when grant 1 ends, the next poll pushes grant 2 with its
  own 40 GB and an expiry of day 77.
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

*Amended 2026-12-26 (x-ui encoding).* The x-ui counter is never reset, so the allowance is
encoded against the live counter: `total = live counter + the current grant's remaining
traffic` (a fresh grant's remaining is its quota). "Add the new quota to the previous total"
would carry a time-ended grant's unused traffic into the next grant and break D2. The expiry
is always **overridden** with the current grant's own end, never added. Usage that arrives
between the grant's end and the next poll is charged to the ended grant and forgiven, the same
way User Manager treats it. *Implemented 2026-12-26.*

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
- The financial details beyond these rules stay open with D5.
- *Amended 2026-12-28:* Q9 is closed in Docs/51. A rejected receipt or a debt blocks the
  whole account and the dependents who cannot renew, and leaves queued grants untouched.
  Docs/51 also removes the manual wallet adjustment, so the compensation path of a
  migrated grant stays open until D5 is implemented. D5 itself is still not implemented.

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

*Owner decision 2026-12-26: D6 stays as written, and the override is mandatory on every
profile.* The profile name gains `-u{n}` (`-u0` = unlimited connections), so two grants that
differ only in the connection count never share a profile row (`CheckProfile` adopts a
same-named row without checking its override). `CheckUser` writes the user-level
`shared-users` only when it creates the user: the legacy cohort's rows carry no override and
still obey the user value, which equals the legacy head's count. The first-auth read-back
looks the `-u{n}` name up and falls back to the pre-D6 name for a grant assigned before this
release. *Implemented 2026-12-26.*

### D7 — x-ui: the current grant only, no counter reset (replaced 2026-12-26)

The lookahead run and its reducing corrections are **withdrawn**. x-ui follows the same
sequential rule as User Manager, driven by the panel:

- **Push.** Only the current grant is pushed: `total = live counter + the grant's remaining
  traffic`, `expiryTime` overridden with the grant's own end (its stamped start plus its
  days; 0 = unlimited), `limitIp` from the grant. A queued grant is never pushed. The
  counter is never reset, so a push never voids the anchor (D2 as amended).
- **Transition.** After each poll of the 300-second collector (`XuiTrafficOptions:IntervalSeconds`),
  under the same realm token, the panel stamps the transitions of that realm's accounts and
  pushes the grant that became the head. A boundary therefore costs the user at most one poll
  interval of disconnection — accepted for every boundary, not only for a `limitIp` change
  (Q6 as amended).
- **Settlement.** A settlement reconciles the client to the timeline's current grant under
  the realm token; it never pushes the row it just wrote when that row is queued.
- **Failure.** If the panel or the collector stops, a client stays disabled at its boundary
  until the next successful run; the collector's failure is logged per realm.

*Superseded text (2026-12-22): consecutive grants with the same `limitIp` pushed as one
combined allowance, a minute-level job resetting the counter at each time boundary, and the
expiry pulled forward at the poll after a traffic boundary.*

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
  *(Historical: until the push rule of 2026-12-26 landed, every settled purchase kept
  assigning its own profile, so a queued grant's clock ran on the router while the panel
  listed it as queued.)*
- **x-ui first-auth.** Stays refused (Docs/39 D9 unchanged).

*Landed 2026-12-24 (the transition service):* the stamped transitions (`Queued → Active` with
`Renewal.StartAt`, `→ Consumed`/`Expired`), the observed start as the engine's fact, and the
queued first-auth deadline counted from the actual head-open moment (`Renewal.ActivationDeadlineDays`).

*Amended 2026-12-26 — the push rule (owner decision).* Assigning a queued first-auth grant
early does not burn its validity: a first-auth profile waits. So the push follows one rule on
both data planes, evaluated at settlement and after every transition run:

> A live grant whose `Renewal.AppliedAt` is NULL is pushed when it is the head, **or** when it
> is a first-auth grant and every grant ahead of it has `AppliedAt` set.

- The owner confirmed that the probed concerns (a waiting profile's limitations, an early
  start on re-authentication, the order of two waiting rows) do not arise on the deployed
  RouterOS versions.
- The rule needs no cascade step: a first-auth grant left behind is pushed by the same run
  that applies the grant ahead of it, before that grant can end on the router. A push that
  failed is retried by the next run, because `AppliedAt` stays NULL.
- `AppliedAt` is the per-grant marker that a push happened. It is needed because two grants
  of the same shape share one profile name and VM04 rejects `comment` (Docs/39 D13), so the
  router cannot tell whether the grant at the head was already assigned; without the marker
  the promotion would assign it a second time.
- A User Manager assignment of a grant the panel shows ended or expired is removed. This is
  required on versions where a first-auth profile never leaves `waiting` (Docs/39 D10): such
  a profile answers authentication without ever starting its validity, so only the panel can
  end it. The legacy head's component assignments stay while the legacy head is current; the
  first promotion behind it removes them.
- On User Manager a boundary is applied by the hourly job (the session sync stays hourly
  because of the Docs/27 caps), so an ordinary grant that follows another can start up to
  about an hour late; a first-auth grant pushed ahead of time starts without a gap.
- x-ui refuses first-auth, so on x-ui the rule reduces to "push the head".

*Implemented 2026-12-26.*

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
contracts). *Owner decision 2026-12-26:* a first-auth grant gets no notice at its activation;
D13 covers ordinary grants only.

### Q9 — Closed 2026-12-28

A rejected receipt or a debt blocks the whole account and the Active accounts of dependents
who cannot renew. Queued grants are left untouched. The cascade and the threshold sweep
change account status; they do not rewrite the sequential timeline. After the financial
cause is cleared, the queue continues. See Docs/51 §4 and Docs/52 §6.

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
  rules the deploy window (the phase-6 record below). The two `Renewal` anchor columns stay
  readable as the transitional source for one release, then are dropped (root `TODO.md`).
  *Amended 2026-12-26:* `ExternalId`/`AppliedVersion` are not added — the per-grant
  `Renewal.AppliedAt` marker replaced the account-level applied version. A push no longer
  re-bases the binding, because the counter is never reset (D7 as amended).*
- **No data plane queues grants.** The D8 probe showed User Manager runs assigned profiles
  concurrently, and x-ui holds one client state, so both adapters push what the rule of D8
  names and nothing above Infrastructure asks for a kind (the Docs/43 D4 rule). The
  capability flags of the original design were not added.
- **The push rule instead of a versioned reconciler** *(amended 2026-12-26)*. One
  application service evaluates the D8 rule for an account and pushes each eligible grant
  through the account dispatcher; a successful push stamps `AppliedAt`. The settlement, the
  hourly transition run and the x-ui collector call it. A failed push leaves `AppliedAt`
  NULL and the next run retries it. The settlement keeps its existing compensation (a failed
  push rolls the purchase back).
- **One usage shape per grant.** The account's cumulative usage (the `TrafficData` rows)
  minus the grant's `Renewal.UsageAtStart` is the grant's usage on both data planes; the
  legacy head keeps the `LegacyStacked` mapping of D11.
- **First-auth is a grant property** whose start is observed, never assumed (D8).

```mermaid
flowchart LR
  Purchase["Purchase / settlement"] --> Grants["PlanGrant (append)"]
  Usage["Usage ingestion"] --> Events["UsageEvent"]
  Grants --> Engine["Timeline engine (pure)"]
  Events --> Engine
  Engine --> Ent["AccountEntitlement (Version++)"]
  Ent --> Push["Push rule (AppliedAt)"]
  Push -->|"head, or first-auth ahead of time"| AR["Radius adapter"]
  Push -->|"current grant only"| AX["x-ui adapter"]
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
  A new grant is appended to the queue; nothing is merged at purchase time. *Since 2026-12-26
  the settlement writes neither `ExpirationDate` (except a first-auth deadline) nor
  `CumulativeTrafficLeft` on the new row.*
- `PlanPurchase.Quote` `State*` inputs (D12).
- `PlanApplication.EnsureNotPendingActivation` (D8 lifts the refusal).

**No plan data (ownership and status only)**

- `AccountRadiusSyncService.DeactivateInvalidRadiusUsers` — ownership is a `PlanState` row
  (Docs/17 D17); only `Status` and `RealmId` are read.
- `XuiTrafficRebaseline` — uses the view only to list a realm's accounts.

**Replaced**

- `PlanUsageReader` (the per-data-plane decision source, Docs/17 D14, Docs/46 D1) is replaced by
  `AccountEntitlement`. *Since 2026-12-26 the reader answers the account's cumulative usage,
  last activity and — for a legacy head only — the stacked expiry and remaining; every
  sequential decision reads the timeline.*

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
| Q6 | The x-ui transition gap. | Accepted up to the poll interval (300 s) — since 2026-12-26 for every boundary, because x-ui pushes the current grant only (D7 as amended). |
| Q7 | Who detects a transition. | D8 — the engine predicts, an observed start overrides. |
| Q8 | Realm switch with a queue. | D10 — re-pick only when nothing is left. |
| Q9 | Rejected receipt versus a queued grant. | Closed 2026-12-28: block the whole account and dependents who cannot renew; leave queued grants untouched (Docs/51). |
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
7. **User Manager queue probe** on the test VM, then the **push rule and adapters** (D6–D8:
   `AppliedAt`, the per-grant usage offset, the x-ui transition in the collector).
   *Implemented 2026-12-26 in the simplified shape of the 2026-12-26 amendments.*
8. **D5 grant revoke and refund.** Q9 is closed; D5 is still not implemented.
9. **D11 migration.** *Implemented 2026-12-24.*

## 9. Open issues

- **D5 — grant revoke with refund** (phase 8). Not implemented; the rules above stand.
  Docs/51 removed the manual wallet adjustment, so compensation of a migrated grant needs
  a replacement path if D5 is implemented.
- **Q9 — closed 2026-12-28.** A rejected receipt or a debt blocks the whole account and
  dependents who cannot renew, and leaves queued grants untouched (Docs/51 §4).

Both items were carried over from the root `planstate.md` summary, which was removed on
2026-12-26 because every other item in it is recorded here.

Each phase lands as small themed commits, gets its own amendment here, and updates the
[Docs/18](18-test-coverage.md) §4 matrix when it adds tests. `AGENTS.md` conventions change only
with the phase that changes the behaviour they describe.

Follow [Docs/54](54-renewal-payment-implementation-plan.md) for the remaining D5 refund work and the release-gated legacy counter cleanup.

## 8. References

- [Docs/57](57-finance-phase2-receipts-and-blocking.md) — receipt review and the implemented financial blocking rules (Q9).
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
