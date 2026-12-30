# 54 — Renewal and payment implementation plan

> **خلاصه**: برنامهٔ اجرای پرداخت و تمدید، ابطال پلن با عودت، و حذف ستون‌های قدیمی شمارنده در هفت فاز با معیار پایان و مرز انتشار مشخص.

This plan sequences the agreed [product rules](51-renewal-payment-scenarios.md), [technical design](52-renewal-payment-technical-design.md), and [wallet money flows](53-wallet-money-flows.md), followed by the remaining [sequential renewal work](50-sequential-renewal.md#9-open-issues). Keep product and technical decisions in their owning records. Track dependencies, progress and release evidence here.

## Phase tracker

| Phase | Work | Entry point | Status |
|---|---|---|---|
| 0 | Existing data and migration plan | Current schema and purchase flows | Closed 2026-12-29 — [Docs/55](55-finance-migration-baseline.md); fixture classes land with Phase 1+ |
| 1 | Invoice, threshold and outbox foundation | Phase 0 migration plan | Implemented 2026-12-29 — [Docs/56](56-finance-phase1-foundation.md) |
| 2 | Receipts, wallet and financial blocking | Phase 1 foundation | Implemented and verified locally 2026-12-30 — [Docs/57](57-finance-phase2-receipts-and-blocking.md) |
| 3 | Purchase, renewal and invoices page | Phase 2 financial rules | Planned |
| 4 | Delivered-purchase rejection and finance release | Phase 3 end-to-end flow | Planned |
| 5 | D5 grant revoke with refund | Finance implementation and the outstanding refund decisions | Planned |
| 6 | Retire legacy counter columns | Verified production counter migration and the compatibility release window | Planned |

Land each phase in small commits grouped by responsibility. Record its commit references, test results and any remaining constraints in this tracker. An optional phase checklist can be kept in a temporary file. Before deleting it, record its durable decisions in the owning documents and its execution evidence here. Update the [coverage matrix](18-test-coverage.md) §4 with each implementation change.

## Phase 0 — Existing data and migration plan

- Review existing `Pending` and `Verifying` invoices, historical receipts, wallet rows and linked renewals. Identify receipts that the current implementation already counted or used to deliver a grant. Specify how those records move to the new model without posting another credit, taking another debit or creating a duplicate grant.
- Define the upgrade fixtures alongside fresh-install fixtures. Include groups with `NULL` thresholds and the expected preview of accounts affected by the new floor before the regular sweep.

**Complete when.** Each existing invoice and receipt cohort has an upgrade rule and representative fixtures, and the first-sweep preview has defined eligibility and counted-balance inputs.

**Evidence 2026-12-29 ([Docs/55](55-finance-migration-baseline.md)).** Production reviewed read-only: 88 invoices with **zero open** (`Pending`/`Verifying`), 916 wallet rows all `Completed`, both group thresholds already −500,000 (no `NULL` backfill rows), no cascade-rejected rows, no `Blocked` accounts — the first-sweep preview is empty. Owner decisions: every invoice is resolved before the first finance deployment (Docs/55 D1) and the boundary `Verifying` residual is auto-completed by the migration block (D2). Production runs `master` (no `Renewal.State`), so the release carries the full develop delta. V1–V5 answered 2026-12-29: the 8 canceled invoices were never settled (stay `Canceled`), zero orphan wallet codes (no collision guard needed), zero negative balances, and exactly two inert receipt-holding half-states (10002, 10132) that stay untouched. Phase 0 is closed at the decision level; the executable fixture classes (Docs/55 §5) land with the phases that write the guarded blocks, per Phase 1's completion criterion.

## Phase 1 — Invoice, threshold and outbox foundation

- Add the independent `InvoiceStatus` mapping, `Invoice.PurchaseOutcome`, numeric receipt amount, personal threshold and group threshold migration. Preserve stored status values and use guarded, repeatable SQL migrations.
- Implement transactional outbox storage and the server application worker from [Docs/52 §9](52-renewal-payment-technical-design.md#9-transaction-and-recovery-decisions). Cover the three-attempt schedule, five-second spacing, terminal failure, and reactivation of the same work item with an exclusive claim.

**Complete when.** Fresh install and upgrade fixtures pass. Tests show atomic writes, safe recovery after an uncertain acknowledgement, and one execution when concurrent requests target the same outbox item.

**Evidence 2026-12-29 ([Docs/56](56-finance-phase1-foundation.md)).** Landed: the independent `InvoiceStatus` enum (stored values preserved, `Delivered=6`), `Invoice.PurchaseOutcome` and `ReceiptAmount` (with the `= Payable` CHECK), `PanelUser.PersonalThreshold` (storage only — the effective-floor read and the admin edit surface land with Phase 2), `UserGroup.Threshold` `NOT NULL DEFAULT 0` (guarded backfill, CHECK swap, the "null = sweep off" semantic retired), the [Docs/55](55-finance-migration-baseline.md) D2 boundary block inside `Invoice.sql` (still-Verifying residual auto-complete, the `Delivered` stamp scoped to the residual so the historical cohort stays unstamped), and the transactional outbox: `Outbox`/`OutboxAttempt` tables, `IOutboxRepository` (MERGE upsert on the work key, CTE atomic claim with the `NextDueAt` lease, fenced outcome writes), `IOutboxService` + `IOutboxEffectHandler` + the five-second `OutboxWorker` Quartz job (no effect handler registered yet — Phase 3 wires the grant-application handler; an unhandled kind goes terminal, never silent). The Docs/55 §5 fixtures F1–F4/F6/F7 live in `FinanceMigrationTest`. Tests: `Prerequisite!=Vm` 1353/1353 (the local Mssql tier included) — the exclusivity/fencing guarantees on the real database (`OutboxRepositoryTest`), the schedule on a controlled clock (`OutboxServiceTest`), the migrations (`FinanceMigrationTest`). Remaining for later phases: the counted-balance rule change stays Phase 2 (`CountedRowSql` untouched); the receipt submission/edit paths that write `ReceiptAmount` land with Phase 2.

## Phase 2 — Receipts, wallet and financial blocking

- Implement receipt submission, edit, approval and rejection, including rejection after approval. Connect user top-up, admin bank deposit and Gift to invoice-backed postings. Remove direct wallet adjustment as the invoice-backed replacement paths become available at the finance release.
- Apply the agreed counted-balance rule with zero financial effect for `Verifying`. Implement cascade and restore, direct and inherited blocking causes, and fresh threshold reads for settlement with batched reads for the periodic sweep.

**Complete when.** Real-database tests verify approval and reversal exactly once, zero balance effect before approval, and independent release of the threshold and cascade causes for affected accounts and dependents.

**Implementation evidence.** The foundation for this phase landed in `80e20409`, `7542355e`, `da273319`, `f1c870ab`, `89b91f6a`, `7c1e6850` and `7a332c77`. Follow-up `79e5b34a` serializes receipt registration with issue, makes the financial audit transactional and extends real-database blocking coverage. Commit `595eb3e1` completes the receipt screens and aligns the group form with the default floor of zero. The invoice-page cancellation workflow and approved Plan settlement belong to Phase 3.

**Backend verification 2026-12-30.** All 1,353 tests in `Prerequisite!=Vm` passed, including the SQL Server receipt lifecycle and independent financial-cause release tests. The full VM tier is part of the finance release verification in Phase 4.

**Frontend verification 2026-12-30.** All 423 FirefoxHeadless tests passed, including the receipt screens and group-floor form. The production build and `check-theme` passed. The build reported an initial-bundle budget warning and skipped nine CSS selectors.

## Phase 3 — Purchase, renewal and invoices page

- Implement A1, A2 and B for renewals and first purchases, including on-behalf payer resolution, three-way estimates and the single-open-invoice rule. Use the live balance and floor at settlement while preserving the invoice price snapshot.
- Complete invoices list, badge, payment, cancellation and **Continue** from API to frontend. Cover pending settlement, an open bill whose amount differs from current debt, business refusal after approved prepayment, and server application through the outbox.

**Complete when.** End-to-end cases cover wallet payment, credit delivery, prepayment and recovery. Changing the balance takes the correct settlement path, and repeated or concurrent actions create a single financial outcome and grant.

## Phase 4 — Delivered-purchase rejection and finance release

- Implement admin rejection for queued, current, consumed and migrated grants. Apply the invoice and receipt rules independently of the grant's timeline position. Reconcile server application and any successor grant through the existing timeline rules and the outbox.
- Reconcile the upgrade fixtures, prepare the read-only pre-deployment report, and verify the SQL Server, router VM and frontend flows. Run the repository's full backend and frontend verification before closing the release. Execute the first post-migration sweep at its regular scheduled interval.

**Complete when.** The finance release verifies invoice cancellation, continued receipt review and preservation of approved payment where applicable. Record migration and test evidence in the release, including the projected sweep scope.

## Phase 5 — D5 grant revoke with refund

- Before implementation, settle the refund basis for A2 purchases that remain unpaid or partly paid and resolve the migrated-grant compensation question after removal of `Adjust`. Record the answers in [Docs/50 D5](50-sequential-renewal.md#d5--grants-are-immutable-cancellation-with-refund).
- Implement queued and current-grant revocation, snapshotted refund basis, current-grant fee and proration, usage freshness, refund to the original payer, and server transition or disablement. Reuse the invoice and wallet rules and the outbox from the finance implementation.

**Complete when.** Tests show an auditable, single refund to the original payer, correct handling of queue and current grants, and successful reconciliation of server state. Publish D5 as a separate release from the finance changes.

## Phase 6 — Retire legacy counter columns

- Confirm the production copy to `DataPlaneBinding` and the compatibility release window recorded in [TODO.md](../TODO.md). Verify current reads and writes no longer depend on the `Renewal.LastSeenCounter` and `Renewal.LastPollTime` fallback.
- Remove the fallback and the physical columns in a separate schema change. Verify both fresh install and upgrade, including that the first x-ui poll after migration neither loses nor double-counts usage.

**Complete when.** Production migration evidence, compatibility checks and real-database plus x-ui VM results support removing the old columns. This phase can proceed independently of D5 once its own preconditions are met.

## Release boundaries

- **Finance.** Release after phase 4 so receipt accounting, approval, purchase settlement, server recovery and the invoice UI change together. Phase commits may be reviewed incrementally on the implementation branch.
- **D5 refund.** Release after phase 5 and its separate refund verification.
- **Counter cleanup.** Release phase 6 after its migration and compatibility checks.
