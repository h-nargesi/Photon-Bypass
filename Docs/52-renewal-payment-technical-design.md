# 52 — Threshold renewal and payment: technical design

> **خلاصه**: طراحی فنی مکمل Docs/51 برای رسید، فاکتور، تسویه، آبشار و sweep؛ پیاده‌سازی هنوز انجام نشده است.

Status: **Technical design for implementation. Product rules live in Docs/51.** Amended 2026-12-28 after Docs/50 landed and the finance discussion of the same day. Amended 2026-12-29 with the closed product decisions of that day (Docs/51 §6).

This record is separate from the product record so requirements and implementation stay apart. Every counted-money path, actor and approval stage is listed in [Docs/53](53-wallet-money-flows.md). Any mention of current behaviour is a baseline description; current code does not yet execute these new decisions. Before implementation, the remaining technical open items must be closed and the other code-facing documents must be aligned. The earlier note about dotted panel names versus VPN username shape is outside this finance decision; follow it in the prefix/username records.

Finance settlement delivers a grant and makes it **allowed to be applied** on the server. The Docs/50 push rule then decides whether that grant is pushed now or stays queued.

## 0. Symbols and definitions

| Title | Symbol | Meaning |
|---|---|---|
| Counted balance | `B` | The payer's counted balance: `Completed` credits and purchase debits in `Completed`/`Rejected` under the ledger rules. No `Verifying` credit is counted. This is an intentional change from the current `WalletRepository.CountedRowSql`. |
| Strict balance | `S` | The balance with no receipt awaiting review (`GetBalance(user, include_verifying: false)`). Under the new rule, `S` and `B` are equal for new receipts. The name `S` is kept for cascade formulas and compatibility with current code. |
| Effective threshold | `T` | The payer's personal override when one exists; otherwise that payer's group threshold. The same value applies to `NewAccount` and renewal. The group threshold is `NOT NULL DEFAULT 0`, and both values are constrained to `≤ 0`. Changing a threshold does not run an immediate sweep. |
| Renewal cost | `E` | The final renewal price (the calculator output, `quote.Price`). It is snapshotted on the invoice at issue, and settlement never prices again (Docs/29). |
| Distance to the floor | | `B − T` — the largest amount that can be spent from the wallet without taking the balance below the threshold floor. |
| Payer | payer | According to Docs/40: a dependent with a manager pays from that manager's wallet; every other target pays from its own. Balance, personal threshold and the financial sweep resolve on this payer, not on the target. |
| Actor | actor | The logged-in user who starts the request. Non-financial new-account gates apply to the actor. The wallet and invoice belong to the payer; the delivered service belongs to the target. |
| Receipt amount | `ReceiptAmount` | The payment amount entered on the receipt form, numeric and in Toman. It must equal that invoice's `Payable`. A different amount is refused. |
| Open invoice | | At most one per payer at a time: `Pending` with payable > 0, a `Delivered` bill, or `Verifying`. A new issue automatically cancels `Pending` and `Delivered`. An existing `Verifying` invoice refuses a new issue. |
| Bill | | An invoice in `Delivered`: a purchase that was delivered and whose amount is still unpaid. |
| Grant | | One sequential purchase row (Docs/50). Finance delivery records the grant. Server application follows the Docs/50 push rule. |

A receipt awaiting review (`Verifying`) has **zero effect** on `GetBalance`, `GetBalances`, netting, the purchase gate, the sweep, the cascade shortfall and restore. This contract must be applied identically in the counting SQL and in its mock.

## 1. Invariants

| # | Invariant |
|---|---|
| D1 | **Financial health:** a prepayment invoice is not delivered until payment is approved. A new purchase debit must leave the balance on or above the floor. An approved payment counts even if it only partially covers existing debt. Submitting a receipt alone does not change the balance. The floor check at settlement runs inside `IAccountSettlementGate.RunExclusively` on a fresh balance, so concurrent settlements cannot break the floor. |
| D2 | **Credit gate and execution:** credit renewal is allowed only when `B − E ≥ T`, and then it runs automatically. The user does not choose it separately. If the condition fails, credit is forbidden and the prepayment path `E − B` stays open. The issue-time check is a preview; the settlement-time check is authoritative. |
| D3 | **The threshold is a facility, not a debt incentive and not a punishment tool:** debt between the floor and zero has no due date and no punitive consequence. The invoices-page badge counts only open invoices. Cancelling a bill drops it from the badge, and the debt is visible as a negative balance. Each payer's risk exposure is at most `|T|`. |
| D4 | **Receipt rejection and the cascade do not refund a delivered purchase** (Docs/15 review D1 for the cascade): a cascade `Rejected` debit stays counted. Separate rejection of the delivered purchase itself sets this invariant aside: the debit leaves the counted balance and the grant is taken out of service according to its timeline place. |
| D5 | **One open invoice per payer:** issuing a new invoice automatically marks that payer's unpaid `Pending` and `Delivered` invoices `Canceled` in the same transaction, before the new invoice is inserted. The debit of a cancelled bill stays in the wallet. If a `Verifying` invoice exists, issue is refused and no new invoice is created; in case B the renewal does not proceed. Top-up and Plan are both subject to this rule. This amends Docs/34 D5 to that extent. |
| D6 | **Bill arithmetic:** the bill amount in the credit case is exactly `E − B`, the negation of the wallet balance immediately after delivery. |
| D7 | **Snapshot price:** every invoice amount is fixed at issue. A later change of plan, price or balance makes the earlier invoice stale, and the standard answer is cancel and re-issue (section 5). |
| D8 | **Finance does not own the push:** settlement records the grant and makes it allowed to be applied. Docs/50 decides whether the grant is the head and is pushed, or stays queued. |

## 2. Renewal issue scenarios

### 2.0. Non-financial gates — before any money decision

These refusals are independent of money. Their order stays the same as current code, except where Docs/50 already changed them:

- **Suspended** account: renewal is refused (Docs/20 D13).
- **Blocked** account (debt): VPN stays off, but the user may take a prepayment invoice and settle the debt. Credit below the floor is forbidden. The prepayment path must not be blocked by this status. After payment and settlement, the account becomes `Active` only when the balance has reached the floor and no other financial blocking cause remains.
- **Pending first-auth activation:** a purchase or estimate on a pending first-auth grant is allowed and queues behind it (Docs/50 D8). The old Docs/39 D5 refusal is gone.
- **Stale** account: a realm re-pick is required only when the account is inactive for the stale window **and** has no unconsumed grant (Docs/50 D10, amending Docs/22 D6).
- **Deactivated** account: renewal is allowed and settlement revives it (`Deactivated → Active` plus re-provisioning — Docs/31 D3).
- **Queue cap:** `ManagementOptions:MaxQueuedGrants` (default 3) is refused at issue and checked again at settlement (Docs/50 D9).
- **NewAccount:** ladder gates (at least `AccountCreator` — Docs/40 D5), the global `AllowNewAccount` freeze, and the owner's prefix (Docs/42). The threshold floor for this purchase is the same renewal `T`.
- **Payer** is resolved by Docs/40. Balance, threshold and the financial sweep follow the payer. The invoice and the wallet debit belong to the payer; the grant is delivered to the target account.
- **Open invoice:** before issue, a `Verifying` invoice of the same payer refuses the request. Unpaid `Pending` and `Delivered` invoices are cancelled automatically (invariant D5).

### 2.1. Case A1 — wallet covers the price (`B ≥ E`)

The wallet balance is greater than or equal to the renewal price. After the user confirms, the renewal form does the following **in the same request**: an invoice is issued with the price snapshot, it is paid at once from the wallet (a debit row of `E` in `Completed`), the grant is delivered and allowed to be applied on the server, and the invoice closes as `Completed`. The user is not sent to the payment page and sees only a success message. After delivery the balance stays `B − E ≥ 0`.

- If an error happens between issue and automatic settlement, the invoice stays `Pending`. The user presses "settle from wallet" on the invoices page, and no money is at risk. This is the existing manual settlement path.
- **Implementation decision:** instead of an invoice born `Completed`, use "issue, then automatic settlement with a status CAS", the twin of the current `SettleWalletCore`, so the error and recovery path stays the existing one.
- Companion clean-up: today this case issues a negative `Payable = E − B`. With A1, `Payable` must be zero.

### 2.2. Case A2 — credit renewal (`B < E` and `B − E ≥ T`)

The balance is not enough for full payment, but after deducting the full price the balance still stays on or above the threshold floor. After the user confirms, the renewal form in the same request issues an invoice with the snapshot, decides "credit" because the money state is acceptable, delivers the grant and makes it allowed to be applied on the server, records a debit of `E` in `Completed`, lets the wallet go negative but never below `T`, and leaves the invoice in the new **`Delivered`** state as an open bill. The bill amount is `E − B` (invariant D6).

- A user with a negative wallet may use this again if the same condition holds for the new purchase. The previous `Delivered` bill is cancelled automatically under invariant D5; the debit stays in the wallet and the new invoice amount includes it. An existing `Verifying` invoice refuses this issue.
- Bill payment has no deadline (invariant D3). The invoices-page badge is the only reminder.
- The floor check must run at settlement, inside the exclusive gate, on a fresh balance (invariant D1). The `Pending → Delivered` CAS prevents a double write.
- Credit settlement goes through the existing settlement core, which since 2026-12-12 syncs usage before it reads remaining (Docs/43 D8). If the account usage sync is busy or fails, settlement stops with a retry message before any write (fail-closed): the credit renewal has no effect yet and the invoice stays `Pending`.
- A2 is automatic. The estimate may show the state and the bill amount, but a separate credit choice is not required.

### 2.3. Case B — prepayment (`B − E < T`)

If deducting the price would take the balance below the floor, the grant is not delivered at that moment. An invoice with `Payable = E − B` is issued. If `B` is negative, the amount covers both the previous debt and the renewal price. An existing `Verifying` invoice of the same payer refuses this issue and the renewal does not proceed. The user's receipt only moves the invoice to `Verifying`; credit is not counted and the purchase is not delivered. The receipt amount must equal `Payable`. Approval credits the wallet and triggers the live settlement checks in §4.3. A rejected receipt marks the invoice `Failed`, and the next attempt needs a new invoice. Because no purchase was delivered yet, no debit was created.

If the state changes between issue and receipt submission (a top-up, rejection of another purchase, an admin document decision), the snapshotted invoice amount may become stale. After a Gift or admin deposit, that stale invoice stays payable: the user may pay the snapshot amount or cancel. Settlement checks at execution time still protect the floor.

### 2.4. User below the floor (`B < T`) — debt prepayment

A user whose balance is below the floor (for example after an approved receipt was rejected) is `Blocked` and VPN service does not work; the user may still take a prepayment invoice. The invoice is issued for `E − B`, and no renewal is delivered until payment is approved. Example: `B = −1000`, `T = −500` and `E = 100` → invoice 1100. Until approval, the renewal is not delivered. After approval, credit is recorded for the invoice amount and a renewal debit of 100 is taken from the wallet. `Blocked` is then lifted only if the balance has reached `T` and no other financial cause remains. Prepayment issue or settlement from `Blocked` must not be confused with the credit-renewal ban.

**Existing documentation mismatch (develop review 2026-12-12):** Docs/44 D5, implemented on develop, says a purchase for a target below the group floor is refused even by the admin, and the AGENTS.md ladder row still counts the D11 floor on the payer. Both treat the current ban as the documented design and conflict with this record's lift. The later owner decision (confirmed 2026-12-09, and again on 2026-12-12) wins: in this conflict this record is the reference. The Docs/44 D5 sentence and the AGENTS.md "D11 floor" mention describe the transition and are corrected together at implementation (section 8).

### 2.5. New purchase (`NewAccount`)

The threshold floor for `NewAccount` is the same payer `T`. A first purchase has no separate floor and does not turn A2 off. The non-financial gates of section 2.0 stay. The payer owns the wallet and the invoice; the service is delivered to the target.

### 2.6. Estimate

An estimate creates no execution commitment, and its pricing is exactly equivalent to the purchase (Docs/34 D3 — effective realm and the account-less branch). Pricing no longer reads live plan state (Docs/50 D12). The financial estimate must read the counted balance; `Verifying` receipts are excluded. The response must show the prepayment amount `E − B` or the A2 bill amount. The exact payload and display remain a technical/frontend decision.

```mermaid
flowchart TB
    R["Renewal form confirmed<br/>quote = E (snapshot)"] --> G{"B ≥ E ?"}
    G -->|yes| A1["A1: issue + pay from wallet + grant allowed to be applied<br/>invoice Completed"]
    G -->|no| G2{"B − E ≥ T ?"}
    G2 -->|yes| A2["A2: issue + grant allowed to be applied + debit E<br/>wallet negative (≥ T) — invoice Delivered (bill E − B)"]
    G2 -->|no| B["B: issue with Payable = E − B<br/>grant allowed to be applied after admin receipt approval"]
```

## 3. Invoice lifecycle

Invoice statuses in the design: `Pending`, `Verifying`, `Completed`, `Failed`, `Canceled`, and the new **`Delivered`** — the purchase was delivered and its debt waits for payment. Current code shares `BalanceStatus` between wallet rows and invoices. Adding `Delivered` must consider a separate invoice enum. `Rejected` is not a receipt status and sits only on the debit of purchases revoked by the cascade.

```mermaid
stateDiagram-v2
    [*] --> Pending: issue (A1/A2/B/TopUp)
    Pending --> Completed: A1 — automatic wallet settlement
    Pending --> Delivered: A2 — credit delivery (debit E)
    Pending --> Verifying: prepayment/TopUp — user receipt (no credit, no delivery)
    Delivered --> Verifying: bill receipt — credit row only, purchase is not run again
    Verifying --> Completed: approve credit and evaluate prepayment settlement
    Verifying --> Failed: admin rejects the evidence; plan and debit stay
    Completed --> Failed: admin rejects an approved receipt or Gift with a reason (+ cascade if needed)
    [*] --> Completed: admin bank deposit with evidence, or Gift invoice
    Pending --> Canceled: payer/admin cancel, or automatic cancel on a new issue
    Verifying --> Canceled: payer/admin cancel the whole invoice; the receipt can no longer be approved
    Delivered --> Canceled: payer/admin cancel, or automatic cancel on a new issue — the debit stays in the wallet
```

Rules of the `Delivered` status:

1. **A receipt on a bill records only credit awaiting review and never runs the purchase again.** That credit has zero effect until the admin approves it. Today's receipt path (`RunRenewalAfterReceipt` → `SettlePurchase`) runs renewal again on every invoice that has an Action, and the current idempotency guard (`GetByWalletCredit`) catches only a duplicate credit row, not a delivered invoice. The `Delivered` path must therefore be separated explicitly. This is the most important regression guard in the tests (section 8).
2. **Receipt acceptance:** `ReceiptAmount` must equal that invoice's `Payable`. A different amount is refused. A stale `Payable` after a balance change does not by itself refuse the receipt: the user may pay the snapshot amount or cancel. While the invoice is `Verifying`, a new invoice cannot be issued, so this invoice must be cancelled first if the user wants a fresh amount.
3. Wallet settlement is not available on `Delivered` (the settle button appears only for `Pending` with a sufficient balance).
4. Approving a bill receipt → `Completed`, and the purchase is not run again. Rejecting a bill receipt → `Failed`; this rejection rejects only the evidence, the debit `E` stays counted, and the grant stays. The remaining debt is collected only by a wallet top-up; the system does not issue a separate collection invoice. The rejection reason is mandatory and is written to History.
5. **Rejecting a delivered purchase** is a separate transition performed by the admin. The purchase debit leaves the counted sum. Its status is not cascade `Rejected`, because that status stays counted. The grant is taken out of service by timeline place:
   - queued: leave the queue; no server change;
   - current: remove from the server; start the next grant, or disable the client if the queue is empty;
   - consumed: nothing remains on the server; the lasting effect is the debit leaving the balance.
6. **One open invoice (invariant D5):** issuing any new invoice, Plan or TopUp, automatically marks every unpaid `Pending` and `Delivered` invoice of the same payer `Canceled`. The bill debit stays in the wallet and is included in the new invoice amount. `Verifying` is not cancelled automatically and blocks issue.

Cancel and edit rules:

- Cancel means the whole invoice becomes `Canceled`. The payer or the admin may cancel `Pending`, `Verifying` or `Delivered`. Cancelling `Verifying` takes the receipt out of review. Returning from `Verifying` to `Pending` is not cancel and does not exist in this design.
- Editing a receipt means image and text are replaced in place while the invoice stays `Verifying`. The edited amount must also stay equal to `Payable`. The previous file is not kept. The edit is not written to History.
- Cancelling a `Delivered` bill removes only the collection instrument. The debit is not deleted. The bill leaves the badge, and the debt is visible as a negative balance. Cancel does not revoke the delivered grant. After cancel, the remaining debt is collected only by a wallet top-up.
- A `Delivered` bill whose `Payable` is stale because the counted balance changed is not cancelled automatically. The user settles the debt by topping up the wallet. To issue that top-up while the bill is still open, the user first cancels the bill, then issues the top-up invoice.
- After a Gift or admin deposit, a stale open invoice stays payable. The user may pay the snapshot amount or cancel.
- For an amount other than `Payable`, the invoice is cancelled and a new invoice is issued.

## 4. Payment scenarios

### 4.1. Automatic wallet payment (A1)

In the same renewal request: issue the invoice, settle from the wallet with a status CAS, run settlement (debit `Completed`, grant delivered and allowed to be applied, revive `Deactivated` if needed) and close the invoice as `Completed`. Settlement goes through the usage-sync step (section 2.2 — fail-closed) and may stop with a retry message; the invoice then stays `Pending`. An error between the other steps also leaves the invoice `Pending`, and the user continues from the invoices page with "settle from wallet". After settlement the threshold rule is evaluated (`Evaluate` — existing behaviour) and the renewal-success email is sent (existing).

### 4.2. Manual wallet settlement

For a Plan invoice in `Pending` when the balance is at least the full price: the "settle from wallet" button (currently on the payment page; after section 5 also on the invoices page), inside the exclusive gate, with a guarded status transition, ending as `Completed`. This path stays.

### 4.3. Receipt payment in case B

User receipt (image or text, and `ReceiptAmount` equal to `Payable`): invoice `Pending → Verifying`; no countable credit is created and **the renewal is not delivered**. A different amount is refused. While the status is `Verifying`, the payer or the admin may replace image and text in place; this is an edit, not a cancel, the previous evidence is not stored, and the edit is not written to History. Admin approval moves the invoice and the credit to `Completed` and, if the invoice is a plan prepayment, delivers that renewal only if all live business checks pass. Debt restore and the threshold evaluation run after the credit is recorded (section 6). Rejection before approval: the invoice goes to `Failed`, no credit or purchase is created, and the mandatory reason is written to History. A reviewed receipt cannot be edited; the next attempt needs a new invoice.

**Business refusal after approval.** Commit the approved credit and `Completed` invoice even if a live business rule prevents purchase. Run restore and threshold evaluation as for a top-up. Record a terminal credit-only outcome and reason. Preserve the original Plan snapshot and receipt for audit. Report one wallet credit and zero purchase debits or grants. A later purchase requires a new invoice. The proposed representation is a separate settlement outcome on the original invoice. No second TopUp invoice is needed.

**Rejection after approval:** a bank invoice with a previously approved receipt, and a Gift invoice, may move from `Completed → Failed` with a mandatory reason. The credit row leaves the balance. A previously delivered purchase does not refund money, but the cascade and sweep may run. Gift does not need `ReceiptAt` to be rejected. The transition must be atomic, idempotent and auditable; repeating the rejection must not remove the credit twice or apply the cascade twice. The reason stays in History. A new messaging service or channel is out of scope.

**Admin entry:** a bank deposit is recorded only when the admin holds the receipt evidence. The admin enters image and text on the invoice, the evidence amount equals the invoice amount, and the invoice starts `Completed`. There is no direct Adjustment. A gift is a separate invoice of kind `Gift`, with no bank evidence and no `ReceiptAmount`, but its credit counts as ordinary credit and the invoice can be rejected. The admin has no path to debit a wallet directly.

### 4.4. Paying a `Delivered` bill

The user opens the bill from the invoices page and submits a receipt equal to the bill amount. Until admin approval the credit is not counted and the earlier purchase is not run again. Approval → `Completed`, and restore / threshold state are evaluated. Receipt rejection → `Failed`; the grant and the debit stay. Rejecting the delivered purchase itself, separate from this rejection, removes the debit from the counted balance and takes the grant out of service by timeline place.

### 4.5. Wallet top-up

Always allowed, even for a user below the floor, unless the payer has a `Verifying` invoice; then TopUp issue is also refused. After a bill is `Failed` or `Canceled`, this top-up is the only collection path for the remaining debt. The UI requests explicit cancellation before issuing a top-up and stops if declined. The API independently enforces D5, including for concurrent requests. A TopUp invoice is issued for the amount the user chooses and, under invariant D5, automatically cancels that payer's unpaid `Pending` and `Delivered` invoices if they are still open. A submitted receipt adds no credit until approval, and its amount must equal `Payable`. Approval records the credit, restores debt and evaluates the threshold. Rejection before approval creates no credit. Rejection after approval removes the credit and runs the cascade/sweep if needed.

### 4.6. Admin bank deposit and gift

There are two kinds of admin credit, and no public Adjust is in scope:

1. A bank receipt the user gave the admin: the admin must hold the evidence, attach it to that payer's invoice, and the amount equals the invoice amount. The invoice starts `Completed` and does not enter the review queue.
2. Gift: positive credit through a `Gift` invoice. It has no bank receipt, counts as ordinary credit, and takes part in restoring rejected purchases. Rejecting Gift from `Completed → Failed` removes the credit and runs the same cascade.

In both cases the money change must be tied to the invoice/ledger and to History. The `WalletApplication.Adjust` endpoint and direct Credit/Debit entry are removed. Direct admin debit of a wallet is out of scope.

An open `Pending`, `Verifying` or `Delivered` invoice does not refuse a Gift or an admin bank deposit. Both are stored already approved, so the one-open-invoice lock of user-issued Plan and TopUp invoices does not apply to them. After that credit, the stale open invoice stays payable. The user may pay it in addition to the Gift or deposit, or cancel it.

### 4.7. On-behalf

The invoice and wallet belong to the resolved payer (Docs/29/40). The payment/invoices page opens in the payer's own view, and wallet fields are shown only in the self view. The `target` parameter and the access rules stay as they are today.

## 5. The invoices page

A "Invoices" section is added to the panel top menu. If an open invoice awaits payment (`Pending` with payable > 0, or a `Delivered` bill), a badge with their count appears beside that section's icon. `Verifying` is not in the badge. After a bill is cancelled, its badge entry is removed.

This page lists every invoice of the user, including `Completed`, `Failed` and `Canceled`. Each invoice shows its own amount, and a submitted receipt amount equals that amount. Detail lines: purchase title, wallet deduction, and a debt-settlement line when payable is greater than the full price.

- **Pay** — in case B, receipt submission (4.3); on a `Delivered` bill, 4.4; on `Pending` with a sufficient balance, settle from wallet (4.2).
- **Cancel** — according to the cancel rules of section 3; then the user returns to the form and a new invoice is issued at the new price.

This page is the answer to a stale amount (invariant D7): an old invoice is a snapshot and is refreshed by cancel and re-issue. Implementation: list and open-count endpoints (the supporting index `IX_Invoice_UserId_Status` on `(UserId, Status)` already exists), badge refresh (navigation or light polling), CoreUI and RTL patterns of Docs/38, and access rules equivalent to `GetInvoice` (self view for wallet fields, `target` parameter).

## 6. Debt enforcement: cascade and sweep

The debt cascade and the threshold sweep are two financial causes of blocking. `Blocked` is a database status and also disables the Radius config. `Suspended` and `Deactivated` are separate axes and are not changed by this process. `Blocked` is lifted only when every financial blocking cause of that account is cleared.

**Q9, closed 2026-12-28.** Neither the cascade nor the sweep rewrites queued grants. `Renewal.State` stays as the timeline left it. Blocking is an account-status action.

| | Layer 1 — debt cascade | Layer 2 — threshold sweep |
|---|---|---|
| Trigger | Rejection of an approved credit, including rejection of a Gift invoice | Periodic sweep for every group; also evaluation after a money event that changes the balance |
| Calculation | `shortfall = max(0, T − S)` | Compare the payer's counted balance with the effective threshold `T` |
| Money action | Eligible purchases from newest, each in full, are revoked (debit → `Rejected`, still counted) until they cover the shortfall; the crossing purchase is also revoked in full. This cascade is not a delivered-purchase rejection and does not refund money | If `B < T`, the accounts in scope become `Blocked` |
| Account scope | The accounts of the revoked purchases, plus the Active accounts of dependents who cannot renew. `Suspended`/`Deactivated` keep their own state | The payer's own `Active` accounts, and the `Active` accounts of dependents whose type is below `Customer` and who cannot renew. A dependent who can renew is out of scope. `Suspended`/`Deactivated` keep their own state |
| Return | Revoked purchases return to `Completed`, oldest first and in full, while the shortfall allows | When `B ≥ T` the threshold cause is cleared; the account becomes `Active` only when no rejected purchase or other financial cause remains |

`Blocked` must be the union of causes, not the exclusive property of the cascade or the sweep: `Rejected purchase exists OR B < T`. Any event that clears one of these causes must re-check the other before `Blocked → Active`. In that way an increase of credit does not re-enable an account that still has a rejected purchase, and cascade restore does not re-enable an account that is still below the floor. The same rule also prevents accidental activation of accounts that were `Suspended` or `Deactivated` before.

**Threshold timing:** `UserGroup.Threshold` is `NOT NULL DEFAULT 0` for every group. The personal threshold is nullable and inherits from the group. Changing a group or personal threshold does not run an immediate sweep; the periodic sweep sees the change. A money event such as credit approval or rejection of an approved credit has its own immediate evaluation. Default zero means a negative balance is below the floor, and A2 credit is impossible for a group or user with `T = 0`.

**Prepayment of a Blocked user:** the A2 ban must not block prepayment-invoice issue. For `B < T`, a Plan invoice with `Payable = E − B` is issued; until payment is approved the renewal is not delivered. In the example `B = −1000`, `T = −500` and `E = 100`, the invoice is 1100; after approval, credit is recorded for the invoice amount and a renewal debit of 100 is taken from the wallet. Financial causes are then recomputed and the account is released if every cause is cleared. An existing `Verifying` invoice refuses this issue as well.

**Restore:** arrival of approved credit — approval of a user receipt or a direct admin bank entry — may restore cascade-revoked purchases from oldest, in full, to `Completed` while the momentary shortfall allows. `Verifying` credit has no money or restore effect. Gift is ordinary credit; rejecting a Gift invoice removes the credit and, if a shortfall appears, runs the same cascade. The cascade does not refund the purchase (invariant D4). Separate rejection of the delivered purchase itself is outside this restore: the debit leaves the counted balance and the grant is taken out of service by timeline place.

**Sweep scope:** balance and threshold belong to the payer. The sweep closes the payer's own Active accounts and the Active accounts of users whose owner is this payer and who cannot renew (`Type` below `Customer`). A dependent who can renew pays from their own wallet and is not blocked by this payer's sweep. The cascade separately blocks the account of the revoked purchase, even when that account belongs to a dependent who can renew, and also the Active accounts of dependents who cannot renew.

## 7. Frontend behaviour on renewal

The renewal API response (`RenewalResult`) must return the decision explicitly: **Paid** (A1 — no payment page, success message), **CreditDelivered** (A2 — success message plus the bill amount and a pointer to the invoices page/badge), **AwaitingPayment** (prepayment B — go to the payment page). Current navigation, which always goes to `payment`, becomes three-way. A `Blocked` user must be able to take an invoice for path B; the account status stays until settlement and every financial cause is cleared. The invoices-page badge is refreshed after every change. The rejection reason is written to History. A new messaging service or a persistent dashboard inbox is not built in this scope; the future capability is recorded in [IDEAS.md, idea 11](../IDEAS.md). Existing notifications stay outside this design.

## 8. Implementation work list

**Backend**

1. `Delivered` status — current `BalanceStatus` is shared by wallet rows and invoices; the new value is meaningful only on an invoice and must never sit on a wallet row (or a separate invoice-status enum is created). Rejection after approval needs a guarded `Completed → Failed` transition; it is allowed for an approved bank receipt or a Gift invoice.
2. `PlanApplication`: A1/A2/B paths; automatic A2 with the `B − E ≥ T` check inside `RunExclusive`; prepayment issue/settlement of `E − B` even for a payer with `Blocked`, with no delivery until payment is approved; `NewAccount` with the same renewal `T`. Before issue, `Verifying` refuses the request and `Pending`/`Delivered` are cancelled automatically. The settlement core already syncs usage before it reads remaining (`EnsureFreshTrafficForSettlement`, Docs/43 D8). Settlement records a sequential grant (Docs/50) and then runs the push rule; a queued ordinary grant is not pushed.
3. `BillingApplication`: receipt registration with no money effect until approval and only with `ReceiptAmount = Payable`; prepayment renewal after approval; bill receipt without running the purchase again; receipt rejection without touching the plan or the debit; delivered-purchase rejection that removes the debit from the counted balance and takes the grant out of service by timeline place; idempotent rejection of previously approved credit and Gift with a mandatory reason; admin bank-deposit auto-approve only with evidence and an equal amount; removal of `WalletApplication.Adjust` and of any direct admin debit.
4. `InvoiceRepository`: numeric `ReceiptAmount` in Toman, constrained to equal `Payable`; in-place edit only in `Verifying` and with no transition to `Pending`; automatic cancel of `Pending` and `Delivered` on issue, and refused issue when `Verifying` exists; guarded transitions for rejection before/after approval, payer/admin cancel, and Gift without `ReceiptAt`; removal of `Verifying` credits from balance, estimate, eligibility, cascade and sweep.
5. `DebtCascadeService` and `WalletThresholdService`: union of `Blocked` causes, no activation until every cause is cleared, database status change together with Radius sync, and preservation of `Suspended`/`Deactivated`. The sweep closes the payer's own accounts and the accounts of dependents who cannot renew. Cascade and sweep leave queued grants untouched. Editing a threshold alone does not run an immediate sweep.
6. API project: financial `RenewalResult` responses; receipt registration and edit with an amount equal to `Payable`; refused issue when `Verifying` is open; invoice list/count/cancel endpoints; delivered-purchase rejection; mandatory rejection reason.

**Frontend:** three-way renewal result (7), invoices page + badge (5), receipt amount/evidence registration and edit, `Blocked` shown with a clear financial reason, payment-page support for `Delivered`, Docs/38 patterns.

**Tests (real-database beside `ReceiptReviewRepositoryTest` + unit):** key regressions — (1) registering/editing `Verifying` changes no balance or purchase and does not return the invoice to `Pending`; (2) eligible prepayment approval delivers once, business refusal credits once without a purchase, and replay after a lost server acknowledgement duplicates neither debit nor grant; (3) rejection before approval has no credit and no cascade; (4) rejection of an approved receipt or Gift removes the credit exactly once and runs the cascade; (5) Gift rejection without `ReceiptAt` is allowed and rejection of an ordinary `Completed` invoice without permission is forbidden; (6) the rejection reason is mandatory and kept in History; (7) a `ReceiptAmount` different from `Payable` is refused, and an amount change is possible only by cancel and re-issue; (8) A2 runs automatically and only when `B − E ≥ T`; (9) the prepayment example `B=−1000`, `T=−500`, `E=100` creates invoice 1100 and does not deliver until approval; (10) Blocked may take a prepayment invoice but service stays off until settlement; (11) the sweep works for every group, blocks the payer's own accounts and dependents who cannot renew, does not block a dependent who can renew, and ignores no other financial cause; (12) an admin bank receipt with evidence starts `Completed` and Gift is recorded without a receipt; (13) only the payer/admin can cancel the whole invoice; (14) changing a threshold alone has no immediate sweep; (15) `NewAccount` has the same `T` as renewal and no separate first-purchase floor; (16) A1/A2/B errors are recoverable and idempotent; (17) a new issue cancels `Pending` and `Delivered`, and if `Verifying` exists no invoice is issued and in case B the renewal does not proceed; (18) bill-receipt rejection keeps the grant and the debit; (19) delivered-purchase rejection removes the debit from the counted balance and takes the grant out of service by timeline place; (20) cascade and sweep leave queued grants untouched. The below-floor ban tests and `Renewal_BlockedAccount_IsRefusedWithTheDebtMessage` must be rewritten to allow the prepayment path. TINYINT parameters as `byte`.

**Documents updated with implementation:** align Docs/15, Docs/28, Docs/34, Docs/39, Docs/44, Docs/50, AGENTS.md, Docs/00 and the Docs/18 matrix with the product rules of Docs/51 and the technical details of this record; close the D11 floor conflict. Receipt amount, the single open invoice, receipt rejection versus purchase rejection, sweep scope, Q9 and the removal of direct admin debit are closed in this record. Land as small themed commits.

## 9. Transaction and recovery decisions

Commit the invoice transition, wallet entries, applicable grant changes, local audit record and transactional outbox entries in one database transaction. Dispatch external work after commit. A business refusal in §4.3 commits the credit-only result. A transient failure before commit rolls back the attempt. On uncertain commit, read the durable outcome before retrying.

After commit, retry only the outstanding side effect. A Radius timeout can mean the server applied the change but the reply was lost. Reconcile against current entitlement before applying it again. Never rerun purchase settlement from the outbox. Test duplicate dispatch, a lost acknowledgement and a newer grant superseding pending work.

Grant revocation with refund belongs to a separate phase (Docs/50 D5). Docs/51 §5 closes the case-B product decision.

### Remaining technical choices

- Define outbox deduplication keys, retry schedule and recovery for persistent failures.
- Confirm the settlement outcome representation and the proposed separate `InvoiceStatus` enum. Preserve existing stored status values.
- Prefer a fresh effective floor read at settlement and batch reads for the sweep. Introduce a personal cache only if measurements justify it.
- Plan the null-to-zero migration and first sweep. Prefer a separate read-only deployment report using the same account eligibility and balance rules as the sweep.
