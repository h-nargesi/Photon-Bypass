# 56 — Finance Phase 1: invoice, threshold and outbox foundation

> **خلاصه**: تصمیم‌های فاز ۱ Docs/54 — enum مستقل `InvoiceStatus`، `PurchaseOutcome` و `ReceiptAmount` روی فاکتور، آستانه‌ی گروه `NOT NULL DEFAULT 0`، آستانه‌ی شخصی، بلوک مرزی D2 و طراحی فیزیکی outbox تراکنشی با worker پنج‌ثانیه‌ای.

Status: **Phase 1 of [Docs/54](54-renewal-payment-implementation-plan.md) — implemented 2026-12-29.** Product rules live in [Docs/51](51-renewal-payment-scenarios.md), the technical design in [Docs/52](52-renewal-payment-technical-design.md), the migration baseline in [Docs/55](55-finance-migration-baseline.md). This record closes the decisions those documents left open for Phase 1 and fixes the physical shape of what landed.

## 1. Invoice status and purchase outcome

- **D1 — `InvoiceStatus` is its own enum.** `Invoice.Status` stops reusing `BalanceStatus` (the wallet-row enum). Values are preserved as stored: `Pending=0`, `Completed=1`, `Failed=2`, `Canceled=3`, `Verifying=4`; **5 stays reserved** for `BalanceStatus.Rejected` (a wallet-row-only status); `Delivered=6` is the open bill (Docs/52 §3). No data migration runs — the wire values are unchanged, so the change is a compile-level sweep of every invoice-status reference. Mixing the two enums is now a compile error, which is the point of the separation.
- **D2 — `Invoice.PurchaseOutcome`** is a nullable TINYINT mapped to the new `PurchaseOutcome` enum with free (new) values: `Delivered=0`, `CreditOnly=1`, `Rejected=2`. Existing rows keep NULL (unset) — the Docs/55 §3 cohort rule: the historical 78 approved receipts and the two inert half-states are never stamped. The D2-of-Docs/55 boundary block is the only writer of a backfill stamp.
- **D3 — `Invoice.ReceiptAmount`** is a nullable INT (Toman) with the DB check `CK_Invoice_ReceiptAmount (ReceiptAmount IS NULL OR ReceiptAmount = Payable)`. The submission and in-place edit paths that write it land with Phase 2; historical receipts keep NULL (their amount was the `Payable` snapshot and they are already reviewed).

## 2. Thresholds

- **D4 — `UserGroup.Threshold` becomes `NOT NULL DEFAULT 0`.** The guarded block in `UserGroup.sql` backfills NULL→0, then alters the column and swaps `CK_UserGroup_Threshold` to `CHECK (Threshold <= 0)` and adds the named default `DF_UserGroup_Threshold`. The "NULL = hourly sweep off" semantic of Docs/28 is retired: the periodic sweep runs for every group (Docs/51 §4). Production has zero NULL thresholds (Docs/55 §1), so the backfill is a no-op there; the F4 fixture covers fresh rewound databases. The entity property is non-nullable; `GetThresholdOfUser` still answers `int?`, where NULL now means *no group at all* (the groupless admin), never a NULL threshold. The dead `Threshold is not null` filters of `GetUserGroupSweep` are removed.
- **D5 — `PanelUser.PersonalThreshold`** is a nullable INT with `CK_PanelUser_PersonalThreshold (PersonalThreshold IS NULL OR PersonalThreshold <= 0)`. Phase 1 adds the storage only: the effective-threshold read path (`isnull(u.PersonalThreshold, g.Threshold)`) and the admin edit surface land with the phases that consume them (Phase 2 reads, per the Docs/54 tracker).

## 3. The boundary block (Docs/55 D2)

The Verifying-residual auto-complete lives at the end of `Invoice.sql`, after the `PurchaseOutcome` column block. It stamps first and flips second, so the stamp only ever touches the boundary residual:

1. `PurchaseOutcome = Delivered` on invoices that are **still `Verifying`**, are Plan (`Kind = 2`), and whose renewal already ran (`Renewal.WalletCredit` → the credit row carrying this invoice's code) — and whose outcome is unset. The still-Verifying predicate is what keeps the historical 78 approved receipts unstamped (F6).
2. Every `Verifying` wallet credit row with an invoice code flips to `Completed`.
3. Every remaining `Verifying` invoice flips to `Completed`.

The block references `Wallet` and `Renewal` from `Invoice.sql`, so the test initializer's table-reference topological sort orders it after both. Idempotent: once flipped, the `Verifying` predicates find nothing (F1 asserts a second run is a no-op).

## 4. Outbox physical design (Docs/52 §9)

- **D6 — two tables, no payload column.** `Outbox` is one row per logical work item with the unique key `UK_Outbox_WorkKey (Kind, SourceId, DestinationId)` — the "unique outbox key for the effect kind, durable source and destination" (Docs/52 §9). `SourceId`/`DestinationId` are plain ints with **no FKs** on purpose: the kind decides what they mean (today only `OutboxEffectKind.GrantApplication`: source = `Renewal.Id`, destination = `VpnAccount.Id`; a revoke kind lands with Phase 5). `OutboxAttempt` is the per-attempt audit child (`ON DELETE CASCADE`, indexed on `OutboxId`) — one row per attempt outcome, kept across runs. There is no payload column: the effect handler reads live domain state at apply time.
- **D7 — the schedule columns.** `Status` (`OutboxStatus`: `Pending=0, Running=1, Applied=2, Failed=3, Closed=4`), `Run` (1-based, incremented by reactivation), `Attempts` (within the current run), `NextDueAt`, `AppliedAt`, `Reason` (terminal failure or close reason), `Created`/`UpdatedAt`. `NextDueAt` doubles as the **claim lease**: a claim sets it to `now + lease`, so a worker that dies mid-attempt leaves a `Running` row whose expired lease the next claim reclaims (the claim counts that reclaimed attempt).
- **D8 — atomic claim and fenced outcomes.** `ClaimNextDue` is a single CTE `UPDATE TOP (1) … OUTPUT` that flips `Pending→Running`, increments `Attempts` and sets the lease, oldest first — the row-level UPDATE is the exclusive claim, so concurrent workers (or concurrent **Continue** calls) can never both own an item. Every outcome write (`MarkApplied`, `MarkRetry`, `MarkFailed`) is fenced by `Status = Running AND Attempts = @attempt` and writes its `OutboxAttempt` row in the same batch — a late completion from a superseded claim (its lease expired and another worker reclaimed) is silently dropped, which is what keeps one logical execution per attempt. `Reactivate` (Continue) is a CAS `Failed→Pending` that starts `Run + 1` with `Attempts` back at zero; `Close` is a CAS from any non-Applied state for an obsolete operation (Docs/52 §9 "close it without sending it to the server"). `Enqueue` is a `MERGE (HOLDLOCK)` upsert on the work key: no row → insert Pending; an open row → returned unchanged (idempotent dispatch); a terminal row → reset for a new run. It runs inside the caller's open transaction — every repo call enlists in `LocalDbContext.CurrentTransaction`.
- **D9 — the worker.** `OutboxService.RunDueAsync` loops `ClaimNextDue → handler.Apply → outcome write`. `OutboxApplyResult` distinguishes `Succeeded`, `Failed(reason)` and `Uncertain` (ack lost): Failed and Uncertain both retry (the *handler* is responsible for the read-back/reconcile before re-sending — the worker only reschedules); Succeeded stamps `AppliedAt`. After **three** failed attempts (per run) the item goes terminal `Failed` with its reason; the debit, grant and payment outcome stay committed (Docs/52 §9). Constants: `MaxAttemptsPerRun = 3`, `RetryDelay = 5 s`, `ClaimLease = 60 s`. Hosting is a new Quartz job `OutboxWorker` (`Application/Outbox`) on a **5-second** cadence, `[DisallowConcurrentExecution]`, started immediately — the "first attempt as soon as the work is dispatched" rule is the producer calling `RunDueAsync` right after its commit (the settlement wires that in Phase 3). The clock is `TimeProvider` throughout, so the schedule is testable with a controlled clock.
- **D10 — the effect handler seam.** `IOutboxEffectHandler` (one per `OutboxEffectKind`, resolved from the DI collection) is the only place a real server operation will live. Phase 1 registers **no** handler — the grant-application handler lands with Phase 3's settlement — and an item whose kind has no handler goes terminal `Failed` with a no-handler reason rather than being skipped.

## 5. Placement

| Piece | Location |
|---|---|
| `InvoiceStatus`, `PurchaseOutcome` enums | `Domain/Account/Model` |
| Outbox entities, enums, `IOutboxRepository` | `Domain/Outbox` (new area) |
| `OutboxRepository` | `Infrastructure/Repository`, registered in `Infrastructure/ServiceFactory` |
| `IOutboxService` + `OutboxService`, `IOutboxEffectHandler`, `OutboxWorker` job | `Application/Outbox`, registered in `Application/ServiceFactory` |
| SQL | guarded blocks in `Invoice.sql`, `UserGroup.sql`, `PanelUser.sql`; new `Outbox.sql`, `OutboxAttempt.sql` |

## 6. Tests

- `FinanceMigrationTest` (real database, Mssql): the Docs/55 §5 fixtures F1 (boundary residual), F2 (never-settled Canceled), F3 (invoice-less legacy rows), F4 (NULL group threshold backfills to 0), F6 (historical approved receipt untouched, outcome unset) and F7 (the two inert half-state shapes untouched). Each re-runs the shipped scripts on rewound/seeded old-shape rows and asserts idempotency, the `RenewalCohortBackfillTest` pattern.
- `OutboxRepositoryTest` (real database, Mssql): the atomic guarantees — one claim under concurrent claims, the fenced outcome drop from a superseded attempt, the upsert-by-key atomicity, reactivation resetting the run, the lease reclaim of a dead claim.
- `OutboxServiceTest` (unit level, controlled clock + fake handler): the three-attempt / five-second schedule, terminal failure after the third attempt, reactivation starting a new run, the Uncertain (ack-lost) retry path, and a handler exception becoming a failed attempt.

The coverage rows are recorded in [Docs/18 §4](18-test-coverage.md).

## 7. Not in Phase 1

The counted-balance rule change (a `Verifying` credit stops counting — Docs/52 §0) is Phase 2; `WalletRepository.CountedRowSql` is untouched here. Receipt submission/edit with `ReceiptAmount`, the effective personal-threshold reads, the invoice lifecycle transitions (`Delivered`, auto-cancel on issue) and every `IOutboxEffectHandler` implementation land with their consuming phases.
