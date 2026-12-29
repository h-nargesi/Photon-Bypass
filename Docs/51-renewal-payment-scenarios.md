# 51 — Threshold renewal and payment: product rules

> **خلاصه**: قواعد محصولی تمدید با آستانه، بررسی رسید، هدیه، رد اعتبار و مسدودی مالی؛ جزئیات فنی در Docs/52 است.

Status: **Product specification for implementation. Product decisions for this phase are closed. Current code does not yet follow every rule in this record.** Amended 2026-12-28 after the sequential-renewal implementation (Docs/50) and the finance discussion of the same day. Amended 2026-12-29: display names of invoice cancel and grant revoke; bill collection after `Failed`/`Canceled`; a stale `Delivered` bill is not auto-cancelled; Gift and admin bank deposit are not blocked by an open invoice; the user cancels an open invoice before a top-up; no exception for migrated grants; a stale invoice stays payable after Gift or admin deposit.

This record owns the user-visible behaviour and the money policy. Persistence, transactions, APIs, locking and tests live in [Docs/52](52-renewal-payment-technical-design.md). If the two records disagree, this one wins for product behaviour and Docs/52 wins for implementation shape.

The sequential grant model of Docs/50 is already live. Finance decides whether a purchase may be delivered. Whether that grant is pushed to the server now, or waits in the queue, is the Docs/50 push rule.

## 1. Terms

| Term | Meaning |
|---|---|
| Counted wallet balance (`B`) | Only approved money counts. A receipt the user submitted and the admin has not approved has no financial effect and takes part in no calculation. |
| Effective threshold (`T`) | The payer's floor: a personal override when one is set, otherwise the group floor. Both values are capped at zero (`T ≤ 0`). The group threshold is `NOT NULL DEFAULT 0`. Changing a threshold does not run an immediate sweep. With `T = 0`, credit renewal (A2) is impossible; credit requires a negative group or personal threshold. |
| Actor | The logged-in user who submits the purchase. Non-financial new-account gates apply to the actor. The threshold floor is the same for a first purchase and a renewal. |
| Renewal price (`E`) | The final plan price at purchase time. The invoice amount follows that snapshot. |
| Receipt awaiting review | Evidence and a declared amount the admin has not yet approved. Until approval it does not enter the balance or any money calculation, and it does not deliver a plan purchase. |
| Approved receipt | A deposit the admin approved, or recorded as already received. Its credit enters the money calculations. |
| Invoice | The financial record of an order and its amount. |
| Bill | An invoice of a purchase that was already delivered and whose amount has not yet been collected through the wallet. A bill is not a separate document type; it is the same invoice in the "delivered and unpaid" state. |
| Grant | One purchase on the sequential timeline (Docs/50). A grant may be queued, current, consumed, expired, or — when Docs/50 D5 lands — revoked. |
| Threshold sweep | The periodic check of each payer's counted balance against the effective floor. If `B < T`, the payer's own Active VPN accounts and the Active VPN accounts of dependents who cannot renew become `Blocked`. A dependent who can renew is outside this sweep. After every financial blocking cause is cleared, only accounts that were Active before may return to `Active`. Changing a threshold does not run an immediate sweep. |
| Invoice cancel | Closing an unpaid or reviewing invoice as `Canceled`. This is a payment action. It does not revoke a delivered grant. Persian display name: **لغو فاکتور**. |
| Grant revoke | Removing a delivered grant and refunding money (Docs/50 D5). This is a plan action. It is not an invoice cancel. The stored grant state for that action is already `Revoked`. Persian display name: **ابطال پلن**. |

### Receipts and the admin

1. A receipt in `Verifying` has no financial effect until the admin approves it, and it delivers no purchase. The receipt amount is numeric, in Toman, and equal to the invoice `Payable`. Any other amount is refused. To pay a different amount, cancel that invoice and issue a new one. Image and text of a `Verifying` receipt may be replaced in place; the previous file is not kept. That replacement is an edit, not a cancel, and it does not return the invoice to `Pending`. The edit itself is not written to History.
2. After approval, the credit enters the calculations. If the payment is a plan prepayment, approval triggers settlement subject to the live checks in §5.
3. An admin who records a bank deposit on behalf of a user must hold the receipt evidence, attach it to the related invoice, and the invoice starts approved. On an on-behalf renewal, if a prepayment invoice is issued, the admin may attach the evidence to that invoice and approve it. This is not a manual wallet adjustment.
4. A gift is ordinary credit recorded through a Gift invoice. It has no bank-receipt image, and its invoice kind is `Gift`. A Gift invoice can be rejected, and rejection has the same money consequences as rejecting any other approved credit.
5. The admin may reject a previously approved receipt or a Gift invoice. The credit leaves the counted balance and the debt cascade and sweep run when needed. A rejection reason is mandatory and is written to History. The earlier approval stays in the record.
6. A `Verifying` receipt may be approved or rejected. Rejecting a receipt rejects only the payment evidence. A delivered plan and its purchase debit stay. After approval or rejection the receipt can no longer be edited.
7. Cancel is not the deletion of evidence. Only the payer and the admin may cancel an invoice, and cancel always marks the whole invoice `Canceled`. Cancelling a `Verifying` invoice takes its receipt out of review, so it can no longer be approved. The next attempt needs a new invoice.
8. Rejecting a delivered purchase is a separate admin action from rejecting a receipt. The purchase debit leaves the counted balance, and the grant is taken out of service according to its place on the timeline (section 4).
9. There is no public or admin path for a free Credit or Debit adjustment of the wallet. `WalletApplication.Adjust` is removed. Wallet changes happen only through invoices, receipts, gifts, and an admin decision to approve or reject a document. The admin cannot debit a wallet by a direct adjustment.

## 2. Renewal and purchase

The live non-financial gates still apply:

- A `Suspended` account cannot renew.
- A `Deactivated` account is revived when the purchase succeeds.
- A stale account needs a realm choice only when it has no unconsumed grant left (Docs/50 D10). A remainder never forces a realm re-pick.
- New-account purchase follows the user-type ladder, the global new-account freeze, and the owner's account prefix.
- The sequential queue cap (`ManagementOptions:MaxQueuedGrants`, default 3) is refused at issue and checked again at settlement (Docs/50 D9).
- A purchase on a pending first-auth grant is allowed and queues behind it (Docs/50 D8). The old Docs/39 D5 refusal is gone.
- Estimate and purchase are priced the same way. Pricing no longer reads live plan-state inputs (Docs/50 D12).

A `Blocked` account has no VPN service, but the user may enter the panel and follow the prepayment and debt-settlement path. Credit renewal below the floor is forbidden. For each payer only one open invoice is allowed: a `Pending` invoice or an unpaid `Delivered` bill is cancelled automatically when a new invoice is issued, and an existing `Verifying` invoice refuses a new issue. In case B that refusal also means the renewal does not proceed.

Finance delivery means the grant is recorded and **allowed to be applied** on the server. Docs/50 then decides whether the grant is the head and is pushed now, or stays queued until the previous grant ends.

### Case A1 — the balance covers the full price (`B ≥ E`)

After the user confirms the renewal, the amount is paid from the wallet and the grant is delivered: it is allowed to be applied on the server. The user does not go to the payment page and sees a success result. If the operation fails, the order stays followable from the invoices page, and the amount must not be deducted twice.

### Case A2 — credit renewal inside the threshold (`B < E` and `B − E ≥ T`)

If `B < E` but `B − E ≥ T`, credit renewal happens automatically. The user does not choose credit separately. The grant is delivered and allowed to be applied on the server, a debit of `E` is recorded, and a `Delivered` invoice stays open for the debt `E − B`. If `T = 0` this case is impossible; a negative threshold is required for A2.

If the balance is already negative, credit may be used again only when `B − E ≥ T` holds again for the new purchase. Only one open invoice is allowed per payer. A `Pending` invoice or an unpaid `Delivered` bill is cancelled automatically when a new invoice is issued; the debit stays in the wallet and is included in the new invoice amount. If a `Verifying` invoice exists, the new issue is refused and the renewal does not proceed.

### Case B — prepayment required (`B − E < T`)

If `B − E < T`, credit renewal is not allowed. A prepayment invoice is issued with `Payable = E − B`. A receipt in `Verifying` neither changes the balance nor delivers the renewal. After receipt approval, payment and renewal run in the same settlement path. If the receipt is rejected, the invoice stays rejected and the next attempt needs a new invoice. A `Pending` invoice can also be settled from the wallet if approved funds later cover the full price.

If the balance is negative, the prepayment covers both the previous debt and the renewal price (`E − B`). Example: `B = −1000`, `T = −500` and `E = 100` issue an invoice of `1100`. Until approval, the renewal is not delivered. After approval, credit is recorded for the invoice amount and a renewal debit of `100` is taken from the wallet. A receipt awaiting review does not cover the debt by itself. If the payer already has a `Verifying` invoice, this issue does not happen and the renewal does not proceed.

### User below the floor (`B < T`)

Purchase on credit is impossible, but prepayment and debt settlement stay open. `Blocked` accounts have no VPN service until payment; a prepayment invoice can still be issued. After payment is approved and the renewal is delivered, the account leaves `Blocked` only when the balance has reached `T` or higher and no other financial blocking cause remains. This rule replaces the former complete purchase ban below the threshold.

### Estimate

A price estimate creates neither a purchase nor a credit commitment. The threshold floor is the same for `NewAccount` and renewal; a first purchase does not create a separate floor and does not turn A2 off. The estimate shows the full plan price and identifies the expected payment path. A1 is payment from the wallet, A2 shows the bill due after delivery, and B shows the prepayment due before delivery.

## 3. Receipt and invoice lifecycle as the user sees it

| Event | Product result |
|---|---|
| User submits a receipt | The receipt awaits review. No credit is added. The plan purchase is not delivered. |
| Admin approves a wallet top-up receipt | Approved credit is added to the wallet. Restorable debts and the sweep are evaluated again. |
| Admin approves a plan-prepayment receipt | Payment is recorded. If live checks pass, the renewal is delivered (§5). The purchase is not issued or priced again. |
| User submits a receipt for a bill | The receipt awaits review. After approval, the receipt amount credits the wallet and the bill closes. Any remaining wallet debt stays due. |
| Admin rejects a receipt awaiting review | Only the payment evidence is rejected. No credit was recorded and nothing is taken from the wallet. A delivered plan and its purchase debit stay. |
| Admin rejects a delivered purchase | Separate from receipt rejection. The debit leaves the counted balance and the grant is taken out of service according to section 4. |
| Admin rejects an approved credit, including Gift | The credit leaves the counted balance. If a shortfall appears, the cascade and sweep run. The rejection reason and the earlier approval stay. This is not a delivered-purchase rejection and does not remove the purchase debit from the balance. |
| Edit of a `Verifying` receipt | This is an edit, not a cancel. The payer or the admin replaces image and text in place. The receipt amount must stay equal to the invoice amount. The previous file is not kept, the invoice does not return to `Pending`, and the edit is not written to History. |
| Admin records a bank deposit | The admin must hold the receipt evidence. The invoice starts approved and countable. The evidence amount equals the invoice amount. |
| Admin records a gift | A `Gift` invoice without a bank receipt. Its credit counts as ordinary credit, and the invoice itself can be rejected. |
| Invoice cancel | Only the payer or the admin. Cancel marks the whole invoice `Canceled`, including `Verifying`, whose receipt can no longer be approved. Deleting or replacing evidence is not called cancel. Cancelling a bill does not revoke a delivered grant. |

The invoices page lists every invoice of the user: awaiting payment, awaiting receipt review, delivered and unpaid, completed, rejected and cancelled. "Invoice" and "bill" may look like two kinds of work to the user, but both are invoice records, and a bill means a delivered purchase with an open debt. Each invoice shows its own amount, and a submitted receipt amount must be that same amount. The badge counts only open invoices awaiting payment (`Pending` with a payable amount, and a `Delivered` bill). After a bill is cancelled, that row stays in the list, leaves the badge, and the debt is visible only as a negative balance.

After a `Delivered` bill becomes `Failed` (receipt rejected) or `Canceled`, the remaining debt is collected only by a wallet top-up. The system does not issue a separate collection invoice. While the bill is open, a change in counted balance leaves it payable at its original amount. The payer may pay that amount or cancel the bill and top up the wallet. Approval credits the amount paid, so any difference stays visible as debt or credit in the wallet. The user explicitly cancels an open invoice before issuing a top-up.

After an admin Gift or bank deposit, a stale open invoice stays payable. The user may pay that invoice in addition to the Gift or deposit, or cancel it.

Status mapping in the design:

| Title | Status | Product meaning |
|---|---|---|
| Awaiting payment | `Pending` | The invoice is issued and waits for payment or a receipt. |
| Awaiting approval | `Verifying` | A receipt is submitted and waits for the admin. Its credit is not counted. |
| Paid | `Completed` | The invoice is settled or its payment is approved. A Gift invoice may start in this state. |
| Delivered | `Delivered` | Credit renewal was delivered and its debt is still unpaid. |
| Rejected | `Failed` | The receipt or invoice was rejected. The UI shows it as rejected. |
| Cancelled | `Canceled` | The payer or the admin cancelled the whole invoice, or a new issue automatically cancelled an unpaid `Pending` or `Delivered` invoice. `Verifying` is not cancelled by a new issue. |

`Rejected` is not an invoice or receipt status. It appears only on the debit row of a purchase that the debt cascade revoked. VPN statuses stay separate: `Active`, `Suspended` (management suspension), `Deactivated` (abandoned lifecycle) and `Blocked` (financial block; VPN stays off until every financial cause is cleared). The user interface must show the financial reason of `Blocked`, not only a generic "blocked" label.

## 4. Debt, restore, sweep, and delivered-purchase rejection

- When a previously approved credit is rejected, the debt cascade may revoke delivered purchases from newest to oldest until the shortfall against the threshold is covered. Each purchase is revoked in full. Its money is not refunded. Rejecting a receipt that was never approved does not run the cascade, because that receipt was never counted.
- After approved credit arrives, revoked purchases are restored from oldest to newest, as far as the balance and the floor allow. A receipt that was only submitted and not yet approved does not restore anything.
- **Q9, closed 2026-12-28.** The cascade and the threshold rule block service and leave queued grants untouched. The cascade affects the whole account of the affected purchase and the Active accounts of the payer's dependents who cannot renew. A dependent account without a cascade-rejected purchase of its own inherits the payer's applicable financial causes. Clear each cause separately. A threshold change can clear the below-floor cause while a cascade-rejected purchase still keeps the affected accounts blocked. The queue continues once all applicable causes clear.
- The periodic sweep runs for every group, because every group threshold is mandatory and the default is zero. If the counted balance is below the floor, the payer's own Active VPN accounts and the Active accounts of dependents who cannot renew become `Blocked`. A dependent who can renew is not blocked by this sweep. When the balance reaches the floor or higher, the threshold cause is cleared. The account stays `Blocked` while another financial cause, such as a rejected purchase, remains. `Suspended` and `Deactivated` are not changed by the sweep.
- Default zero means a group that never set a threshold has **no credit facility**, and any negative balance of that group is swept. `NOT NULL DEFAULT 0` therefore both removes the `null` ambiguity and makes the threshold policy mandatory for every group. Previous `null` values must be converted to zero.
- The personal threshold is nullable. An empty value inherits the group; a set value overrides the group floor for that payer. Only the admin edits it, and the value is also `≤ 0`. Changing a personal or group threshold does not run an immediate sweep; the periodic sweep applies the change.
- **Admin rejection of a delivered purchase**, agreed 2026-12-28, depends on the grant's place:
  - A queued grant leaves the queue. It was never on the server, so the server is left unchanged.
  - The current grant is removed from the server. The next grant starts, or the client is disabled when the queue is empty.
  - A consumed grant has nothing left on the server to remove. The lasting effect is that the debit leaves the counted balance.
  - A migrated grant (`Renewal.State` NULL) has no exception. If this rejection is used on it, the same timeline-place rules apply. No separate compensation path is added after `Adjust` is removed.

  Record and show the rejection as the purchase outcome on the same invoice. An unpaid `Delivered` bill with no receipt is cancelled automatically. A bill already in `Verifying` stays in review. If the transfer is approved, it credits the wallet once and the purchase remains rejected. If the payment was already approved, the invoice stays `Completed` and the approved credit remains counted.

Invoice cancel and grant revoke stay separate. Cancelling a `Delivered` bill removes only the collection instrument. The debit stays, and the delivered grant stays on the timeline.

## 5. Scope and settlement outcomes

1. **Docs/50 D5 — grant revoke with refund.** Scheduled for a separate phase outside this finance implementation. The D5 rules stay as written in Docs/50: a queued grant is refunded in full; the current grant is refunded for its unused share; the basis is the amount actually paid; the admin's plan setting `RefundBasis` is `Time`, `Traffic` or `Max` and is snapshotted on the invoice; the refund goes to the payer of that grant.
2. **Case B with a business refusal.** If the live floor or another business check fails after approval, the original invoice stays `Completed`. The payment counts once as a wallet top-up. No purchase debit or grant is created. Show the payer that the wallet was credited, why the purchase could not proceed and how to buy again with a new invoice. This invoice cannot be settled again.
3. **Temporary failure before purchase.** The payer or an admin who can view the invoice can continue a `Pending` order from that invoice. Recheck the purchase rules and the current balance. When the wallet covers the full snapshotted price, settle the same invoice from the wallet. A failed A2 can continue on the same invoice when it still qualifies for credit and the bill amount is unchanged. If A2 still applies but its bill amount has changed, cancel and re-issue.
4. **Server application after purchase.** Show progress while applying the plan. Try once immediately and up to twice more with five seconds after each preceding failure. If all three attempts fail, show that applying the plan failed. The recorded grant and debit remain in place. The payer or an admin who can view the invoice can use **Continue** to retry just that server operation after the eligibility check.

## 6. Closed decisions

- A `Verifying` receipt is not counted. Submitting a receipt is not approval and does not deliver a purchase.
- Case A2 for an existing account is automatic when `B − E ≥ T`. Credit renewal below the floor is forbidden.
- Below the floor, prepayment and debt settlement are allowed. The invoice amount is `E − B`, and the renewal is not delivered until payment is approved. Reference example: `B = −1000`, `T = −500` and `E = 100` → invoice 1100.
- The receipt amount must equal the invoice amount. A different amount is handled by cancelling that invoice and issuing a new one.
- Only one open invoice is allowed per payer. Unpaid `Pending` and `Delivered` invoices are cancelled automatically when a new invoice is issued. An existing `Verifying` invoice refuses a new issue, and in case B the renewal does not proceed.
- Editing a receipt is not a cancel and does not return the invoice to `Pending`. Cancel marks the whole invoice `Canceled`. A receipt edit is not written to History, and the previous file is not kept.
- Rejecting a receipt rejects only the payment evidence; the plan and the debit stay. Rejecting a delivered purchase removes the debit from the counted balance and takes the grant out of service according to section 4.
- A first purchase has no separate threshold floor. `NewAccount` and renewal share the same `T`.
- `UserGroup.Threshold` is mandatory and defaults to zero. The personal threshold is nullable, admin-only, and capped at zero. Changing a threshold does not run an immediate sweep.
- The admin has no direct Adjustment. A bank deposit must carry evidence, and a gift goes through a Gift invoice. Both are ordinary credit, and a Gift invoice can be rejected. The admin cannot debit a wallet by a direct adjustment.
- The admin may reject an approved receipt. The reason is mandatory, and the same financial cascade applies.
- A `Verifying` receipt may be edited in place. After approval or rejection it can no longer be edited. Only the payer and the admin cancel an invoice.
- The threshold sweep blocks the payer's own accounts and the accounts of dependents who cannot renew. A dependent who can renew is outside this sweep. The account is not released until every financial blocking cause is cleared.
- Q9 is closed: a rejected receipt or a debt blocks the whole account and the dependents who cannot renew, and leaves queued grants untouched.
- Finance delivery means the grant is allowed to be applied on the server. Push versus queue is Docs/50.
- The invoices page lists every invoice. After a bill is cancelled, the badge drops it and the debt is visible only as a negative balance.
- Invoice cancel is displayed as «لغو فاکتور». Grant revoke is displayed as «ابطال پلن».
- After a bill is `Failed` or `Canceled`, debt collection is a wallet top-up only. No separate collection invoice is issued.
- A change in counted balance leaves an open `Delivered` bill payable at the original amount. The payer may pay that amount or cancel the bill and top up the wallet.
- Before a top-up, the UI asks the payer to cancel an open invoice explicitly. If the payer declines, stop. The backend still cancels any remaining Pending or Delivered invoice atomically on issue. Verifying blocks issue until resolved or explicitly cancelled.
- An open invoice does not block a Gift or an admin bank deposit. Both are stored already approved.
- After a Gift or admin deposit, a stale open invoice stays payable. The user may pay it in addition to that credit, or cancel it.
- Migrated grants have no finance exception. Delivered-purchase rejection, if used, follows the same timeline-place rules as any other grant. No replacement compensation path is added after `Adjust` is removed.
- The financial reason of `Blocked` must be visible on the account status. That label or page hint does not replace messaging or a persistent notification.
- The rejection reason is written to financial History. Building a new messaging service or a persistent dashboard notification is out of scope and is recorded as future work in [IDEAS.md, idea 11](../IDEAS.md).
- Other code-facing documents — Docs/15, Docs/28, Docs/34, Docs/39, Docs/44, Docs/50, AGENTS.md and the rest — are updated when this design is implemented, not in this specification pass.

## 7. Document ownership

- This record (51) owns product requirements, scenarios, visible consequences, and phase boundaries.
- [Docs/52](52-renewal-payment-technical-design.md) owns the data model, state transitions, calculations, transaction boundary, API, cascade and sweep algorithms, tests, and the implementation work list.
- [Docs/53](53-wallet-money-flows.md) lists every path that increases or decreases counted wallet money, who starts it, and the stages until approval or rejection.
- Docs/15, Docs/28, Docs/34, Docs/39, Docs/44, Docs/50, AGENTS.md and the current code may still describe earlier rules. They are updated in the implementation phase. Until then, this record and Docs/52 are the change specification.
