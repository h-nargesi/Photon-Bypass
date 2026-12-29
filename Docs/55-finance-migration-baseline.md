# 55 — Finance migration: production baseline and Phase 0 upgrade rules

> **خلاصه**: پایه‌ی داده‌ی production برای انتشار مالی (فاز ۰ Docs/54): بازبینی ۲۰۲۶-۱۲-۲۹، قواعد ارتقای هر cohort، تصمیم مالک برای تعیین تکلیف فاکتورها پیش از انتشار، و پیش‌نمایش خالی جاروی آستانه.

Status: **Phase 0 closed 2026-12-29 (V1–V5 answered). The executable fixture classes of §5 land with the phases that write the guarded blocks they verify.** This record closes the Phase 0 analysis of [Docs/54](54-renewal-payment-implementation-plan.md); product and technical rules stay in [Docs/51](51-renewal-payment-scenarios.md)/[52](52-renewal-payment-technical-design.md). Query results live in `.kilo/result/` (local, not committed); the durable numbers are recorded here.

## 1. Production baseline (reviewed 2026-12-29)

- **Deployment shape: production runs the `master` branch.** `Renewal.State` does not exist there (the cohort-count query failed on the missing column). The finance release therefore carries the full develop delta — the Docs/50 schema (`Renewal.State` + the phase-9 backfill, `AccountEntitlement`, `DataPlaneBinding` and the D11 anchor copy) plus the finance schema of Docs/52 — applied by the standard idempotent guarded blocks. Upgrade fixtures must seed **master-shaped** renewal rows (no `State` values).
- **Scale:** 165 panel users in 2 groups («وب سایت» 27 users, «همکاران» 138 users). Both group thresholds are already `−500,000`; **no `NULL` thresholds exist**, so the `NOT NULL DEFAULT 0` migration backfills zero rows and the "NULL group gets no credit facility" flip affects nobody.
- **Invoices: 88 total.** 80 `Completed` with an approved receipt (79 Plan + 1 TopUp); **8 Plan `Canceled`** (payable sum 960,000, none with a receipt); zero `Pending`, zero `Verifying`, zero `Failed`.
- **Wallet: 916 rows, every one `Completed`** — 458 credits summing 157,000,000 and 458 debits summing 157,000,000, so the system nets to zero. There are **no** rows in `Verifying`, `Failed`, `Canceled`, `Pending` or `Rejected` (cascade) status.
- **Legacy import rows.** 156 wallet rows carry an invoice code and **every one of them matches a live invoice** (codes 10001–10142, exactly the live invoice range — V2). The remaining ≈760 rows (≈378 credits and ≈382 debits) have **no `InvoiceCode`**, no `ActorId` and an empty description — the migration-cohort history. The first Q7 export showed only 200 of them: a truncated first page, all debits.
- **No financial blocking exists anywhere:** no `Blocked` VPN account, no cascade-rejected purchase row, and no user below the floor under either counting rule (the Q4 comparison — counted with `Verifying` versus the new rule — returned no rows). No user has a negative balance at all (V3), so with the system netting to zero every balance is exactly zero.
- **Operational note:** some wallet `Created` values lie in the future relative to the review date (up to 2027-01-06) — import/server clock skew. Harmless for the migration; flagged for the operator.

## 2. Owner decisions for the cutover (2026-12-29)

- **D1 — resolve everything before the first finance deployment.** Every invoice is brought to a terminal state (approved, rejected or cancelled) before the finance release is deployed; the release checklist includes a final open-invoice sweep. Production already has zero open invoices today, so this is a boundary condition, not a backlog.
- **D2 — the boundary safety net.** A receipt submitted in the window after the last cleanup and before the deploy would still sit in `Verifying` at cutover. The guarded migration block resolves that residual terminally: the credit row and its invoice flip to `Completed`, and when the invoice is a Plan whose renewal already ran (`Renewal.WalletCredit` links to the credit row), `PurchaseOutcome` is stamped `Delivered` so the new approval path never re-runs the purchase. No new rows are written — no double credit, debit or grant. Rationale: the old counting rule already counted that credit, so `B` does not jump at cutover; the new reject-after-approval path (Docs/52 §4.3) keeps the admin's claw-back; leaving the row `Verifying` would silently drop `B` and refuse every new issue for that payer (Docs/52 D5).

## 3. Cohort upgrade rules

| Cohort (production shape) | Count | Upgrade rule |
|---|---|---|
| Open `Pending`/`Verifying` invoice + its `Verifying` credit row | 0 | Pre-deploy resolution (D1); residual at the boundary per D2. |
| `Canceled` Plan invoice without a receipt | 8 | V1: no wallet row and no renewal on any of them — never settled (superseded or abandoned pending invoices). They stay `Canceled`, nothing else; the settled-but-stuck correction does not exist in production. |
| Wallet row without `InvoiceCode` (legacy import, both directions) | ≈760 | Stays counted, untouched. No instrument retrofit; the "money only through invoices" rule (Docs/52 §4.6) governs new money only. |
| Wallet row with an invoice code | 156 | V2: every code matches a live invoice (10001–10142); zero orphan codes exist, so no collision with `InvoiceSequence` (start 10001) is possible and Phase 2 needs no by-code collision guard. Nothing to migrate. |
| Group with `NULL` threshold | 0 | The backfill block is a pure schema guard; the generic fixture covers fresh databases. |
| Historical approved receipt (invoice `Completed`, credit `Completed`, renewal delivered) | 78 | Untouched: stays `Completed` and counted, `PurchaseOutcome` left unset — existing invoices retain their recorded payment status (Docs/52 §3). |
| Receipt-holding `Completed` invoice with no credit row (V4/V5 half-state) | 2 — invoices 10002 (TopUp) and 10132 (Plan) | Inert: no counted money, no grant. Stays `Completed`, no `PurchaseOutcome` stamp, untouched by every guarded block. Unreachable by current code (hand-edited or edge-corrupted). |
| Renewal row without `State` (master shape) | all production renewals | The Docs/50 phase-9 guarded backfill classifies them at this deploy; already covered by `RenewalCohortBackfillTest`. |
| `WalletApplication.Adjust` rows (`ActorId` set) | 0 | Nothing to migrate; `Adjust` removal (Phase 2) is a behaviour change only. |

## 4. First-sweep preview

**Definition.** Inputs: the payer's counted balance under the **new** rule (no `Verifying` credit) and the effective floor `T` (the personal override when set, otherwise the group threshold; after the Phase 1 migration no group threshold is `NULL`). A payer below the floor (`B < T`) puts their own `Active` accounts and the `Active` accounts of dependents below `Customer` who cannot renew into `Blocked` (Docs/52 §6); `Suspended`/`Deactivated` stay out. The payer-level query below is the preview input; mapping to accounts is the sweep's own step.

```sql
select u.Id, u.Username, isnull(g.Threshold, 0) as Floor, isnull(b.NewB, 0) as NewB
from PanelUser u
join UserGroup g on g.Id = u.GroupId
left join (
    select UserId, sum(case when Status in (1, 5) then Amount * Direction else 0 end) as NewB
    from Wallet group by UserId
) b on b.UserId = u.Id
where isnull(b.NewB, 0) < isnull(g.Threshold, 0);
```

After Phase 1 adds the personal threshold, the floor expression becomes `isnull(u.PersonalThreshold, isnull(g.Threshold, 0))`.

**Production result (2026-12-29): empty.** Zero users below the floor, zero cascade-rejected purchases, zero `Blocked` accounts — the first regular sweep after migration is a no-op. The Phase 4 read-only pre-deployment report re-runs this same definition.

## 5. Upgrade fixtures (to build — the remaining Phase 0 execution item)

Pattern: `RenewalCohortBackfillTest` (seed old-shape rows, run the guarded block, assert the new shape, assert idempotency). Placement: a real-database test class beside `ReceiptReviewRepositoryTest`, tagged `[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]` and `.Mssql`.

- **F1** residual `Verifying`: a Plan invoice whose renewal ran (→ `Completed` + `PurchaseOutcome = Delivered`) and a TopUp invoice (→ `Completed`); no new wallet rows appear.
- **F2** a never-settled `Canceled` invoice (no wallet row, no renewal) stays exactly as it is.
- **F3** invoice-less legacy rows (both directions) stay counted and untouched.
- **F4** a `NULL`-threshold group backfills to 0.
- **F5** master-shaped renewal rows (no `State`) receive the Docs/50 phase-9 backfill.
- **F6** a historical approved receipt stays `Completed` and counted with `PurchaseOutcome` unset.
- **F7** the two credit-less receipt half-states (10002, 10132) stay untouched by every guarded block.

## 6. Verification results (2026-12-29) — review closed

- **V1 — the 8 `Canceled` invoices:** every row has zero debit rows, zero credit rows and zero renewals — none was ever settled. They are superseded or abandoned pending invoices; all stay `Canceled` and the settled-but-stuck correction of the earlier draft does not exist in production.
- **V2 — wallet↔invoice codes:** 156 coded rows, all matching a live invoice (range 10001–10142, exactly the live invoice range); **zero orphan codes**. No collision with `InvoiceSequence` (start 10001) is possible, so Phase 2 needs no by-`InvoiceCode` collision guard. The remaining ≈760 wallet rows carry no code at all.
- **V3 — negative balances:** zero users with a negative counted balance.
- **V4 — settled-plan debit coverage: one anomaly.** Exactly one `Completed` plan invoice — **10132, user 423, price 180,000** — has no debit row, and it also has **no credit row and no renewal despite carrying a receipt**: a fully inert half-state (no counted money, no grant). The 156 coded rows reconcile only as 78 credits + 78 debits, so **one further receipt-holding invoice lacks its credit row** — V5 identifies it. Context: user 423 was live-testing the wallet-settlement flow on 2026-12-29 (invoice 10140, issued with the balance covering the price, now sits `Canceled` with nothing behind it — a settlement that failed mid-path, the exact recovery scenario Docs/52 §2.1/§5.3 **Continue** addresses), so these rows are most likely hand-edited test data.

**V5 — the credit-less receipts: exactly two, both inert.** Invoice **10002** (TopUp, user 432, 300,000, receipt 2026-12-08) and invoice **10132** (Plan, user 423, 180,000, receipt 2026-12-27) hold a receipt but have **no credit row, no debit and no renewal**. Neither shape is reachable through the current code — `RegisterReceipt` commits the receipt and its credit row atomically and approval only flips statuses — so both are hand-edited or edge-corrupted rows (operator confirmation pending but immaterial). They are inert either way: no counted money, no grant; they stay untouched with no `PurchaseOutcome` stamp. The arithmetic reconciles exactly: the 156 coded rows are 78 receipt credits + 78 purchase debits.

**The data review of Phase 0 is closed.** All verification queries are answered. The executable fixture classes of §5 land with the phases that write the guarded blocks they verify — Phase 1's own completion criterion already includes them (Docs/54).
