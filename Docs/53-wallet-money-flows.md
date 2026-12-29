# 53 — Wallet money flows: every credit and debit

> **خلاصه**: فهرست همهٔ مسیرهایی که موجودی شمرده‌شدهٔ کیف را زیاد یا کم می‌کنند؛ آغازگر هر مسیر کاربر، ادمین یا سیستم است و مراحل تا تأیید یا رد جدا آمده است.

Status: **Catalogue of the target finance model in Docs/51 and Docs/52. Implementation is pending.** Written 2026-12-29 so every money movement can be reviewed in one place.

This record does not invent new product rules. If a path here disagrees with [Docs/51](51-renewal-payment-scenarios.md), Docs/51 wins. Implementation shape stays in [Docs/52](52-renewal-payment-technical-design.md). Current live code still follows Docs/15: a `Verifying` receipt is counted, a plan receipt delivers the purchase at once, and the admin can `Adjust` a wallet. Those live behaviours are the baseline, not this catalogue.

Counted balance (`B`) changes only when a wallet row enters or leaves the counted set. A `Verifying` credit is outside that set. Invoice cancel, receipt edit, and the threshold sweep change documents or account status; they do not by themselves add or remove counted money.

## 1. Who can start a money change

| Actor | What this actor may start |
|---|---|
| User (payer) | Plan purchase, wallet top-up, receipt submit or edit, invoice cancel, wallet settlement of a `Pending` plan invoice whose balance covers the full price. |
| Admin | Receipt approval or rejection, rejection of an already approved receipt or Gift, Gift invoice, bank deposit with evidence, delivered-purchase rejection, invoice cancel. |
| System | Automatic A1 settlement after issue, automatic A2 credit delivery, automatic cancel of unpaid `Pending`/`Delivered` when a new Plan or TopUp is issued, debt cascade after an approved credit is rejected, cascade restore after approved credit arrives, threshold evaluation after a money event. |

The payer is resolved by Docs/40. A dependent with a manager pays from that manager's wallet. The actor who clicks and the payer whose `B` moves can be different people.

## 2. Paths that increase counted money

### 2.1 User wallet top-up

| Step | Who | Counted-money effect |
|---|---|---|
| Issue TopUp for an amount the user chooses | User | None. Unpaid `Pending` and `Delivered` invoices of the same payer become `Canceled`. A `Verifying` invoice refuses the issue. |
| Submit receipt with `ReceiptAmount = Payable` | User | None. Invoice → `Verifying`. |
| Edit image or text while `Verifying` | User or admin | None. |
| Approve receipt | Admin | Credit enters `B`. Cascade restore and threshold evaluation run. Invoice → `Completed`. |
| Reject receipt before approval | Admin | None. Invoice → `Failed`. Reason goes to History. |
| Cancel invoice while `Pending` or `Verifying` | User or admin | None. Invoice → `Canceled`. A `Verifying` receipt can no longer be approved. |
| Reject the approved credit later | Admin | Credit leaves `B`. Cascade and sweep run if a shortfall appears. Invoice `Completed` → `Failed`. |

After a `Delivered` bill is `Failed` or `Canceled`, this top-up is the only collection path for the remaining debt. The UI asks for explicit cancellation first and stops if declined. The API still enforces the issue rules above.

### 2.2 Case B — plan prepayment receipt

The receipt path requires approval before delivery. `Payable = E − B`. If approved wallet funds later cover the full price while the invoice is `Pending`, the payer can settle it from the wallet through §3.1.

| Step | Who | Counted-money effect |
|---|---|---|
| Confirm renewal when `B − E < T` | User | None. Invoice issued `Pending`. No debit yet. |
| Submit receipt | User | None. Invoice → `Verifying`. |
| Approve receipt | Admin | Credit of `Payable` enters `B`, then settlement takes debit `E` and delivers the grant if all live business checks pass. Invoice → `Completed`. |
| Reject receipt before approval | Admin | None. Invoice → `Failed`. No debit was created. |
| Cancel while `Pending` or `Verifying` | User or admin | None. Invoice → `Canceled`. No grant, no debit. |
| Leave the invoice unpaid | User | None. The invoice stays `Pending` until the payer or admin cancels it, or a later Plan/TopUp issue cancels it. |
| Reject the approved credit later | Admin | Credit leaves `B`. The delivered purchase is not refunded by this rejection. Cascade may revoke purchases. |

If any live business check fails, the original invoice stays `Completed`. Count the payment once as a wallet top-up, record the reason and create no debit or grant. A later purchase needs a new invoice. Temporary failures follow Docs/52 §9. Retrying server synchronization has no wallet effect.

### 2.3 Paying a `Delivered` bill

The purchase was already delivered in A2. A `Delivered` bill stays payable at the snapshot amount when debt changes. Paying that amount reduces the live debt or leaves the remainder as wallet credit. The payer can also cancel and top up the wallet.

| Step | Who | Counted-money effect |
|---|---|---|
| Submit receipt equal to the bill `Payable` | User | None. Invoice `Delivered` → `Verifying`. The earlier purchase is not run again. |
| Approve receipt | Admin | Credit enters `B`. Invoice → `Completed`. Restore and threshold evaluation run. |
| Reject receipt | Admin | None. Invoice → `Failed`. Grant and debit stay. Remaining debt is collected only by top-up. |
| Cancel the bill | User or admin | None. Invoice → `Canceled`. Debit stays. Remaining debt is collected only by top-up. |

### 2.4 Admin bank deposit

| Step | Who | Counted-money effect |
|---|---|---|
| Record the deposit with evidence, amount equal to the invoice | Admin | Credit enters `B` at once. Invoice starts `Completed`. No review queue. |
| Reject that approved credit later | Admin | Credit leaves `B`. Cascade and sweep run if needed. |

An open invoice of the payer does not block this deposit. The deposit is stored already approved. After the deposit, a stale open invoice stays payable. The user may pay it in addition to the deposit, or cancel it.

### 2.5 Gift

| Step | Who | Counted-money effect |
|---|---|---|
| Issue a Gift invoice | Admin | Credit enters `B` at once. Invoice starts `Completed`. No bank receipt and no `ReceiptAmount`. |
| Reject the Gift | Admin | Credit leaves `B`. Cascade and sweep run if needed. Invoice → `Failed`. |

An open invoice of the payer does not block a Gift. Gift is ordinary credit and can restore cascade-revoked purchases. After the Gift, a stale open invoice stays payable. The user may pay it in addition to the Gift, or cancel it.

## 3. Paths that decrease counted money

### 3.1 Case A1 — wallet covers the price (`B ≥ E`)

| Step | Who | Counted-money effect |
|---|---|---|
| Confirm renewal | User, then system in the same request | Debit `E` enters `B`. Grant is delivered. Invoice → `Completed`. `Payable` is zero. |
| Automatic settlement fails after issue | System | None yet. Invoice stays `Pending`. |
| **Continue** on a `Pending` Plan invoice when the wallet covers the full price | Payer or admin | Debit `E`. Invoice → `Completed`. This includes invoices originally issued for A2 or B. |

### 3.2 Case A2 — credit renewal (`B < E` and `B − E ≥ T`)

| Step | Who | Counted-money effect |
|---|---|---|
| Confirm renewal | User, then system in the same request | Debit `E`. `B` may go negative but not below `T`. Grant is delivered. Invoice → `Delivered` with bill amount `E − B`. |
| Usage sync busy or failed at settlement | System | None. Invoice stays `Pending`. |
| **Continue** while live checks still allow A2 and `E − B` is unchanged | Payer or admin | Debit `E` once, deliver the grant, and move the same invoice to `Delivered`. If the bill amount changed, cancel and re-issue. |

A2 does not add credit. Collection of the bill is section 2.3 or, after the bill is `Failed`/`Canceled`, section 2.1.

### 3.3 Delivered-purchase rejection

| Step | Who | Counted-money effect |
|---|---|---|
| Reject a delivered purchase, with a reason | Admin | The purchase debit leaves counted `B`. This is not cascade `Rejected`. The grant leaves service by timeline place (Docs/51 §4). |

The invoice records the rejected purchase separately. An unpaid `Delivered` bill without a receipt moves to `Canceled`. A `Verifying` receipt stays in review and can still add wallet credit once if approved. An approved payment remains counted and its invoice stays `Completed`. These payment rules apply independently of the grant's timeline place.

## 4. Paths that change counted status without adding new money

These rows stay inside the counted set or leave a counted status for another counted status. `B` itself does not move unless a later rule says so.

| Path | Who | Effect on counted rows | Effect on `B` |
|---|---|---|---|
| Debt cascade after an approved credit is rejected | System | Newest eligible purchase debits `Completed` → `Rejected`, each in full, until the shortfall against `T` is covered. `Rejected` stays counted. | Unchanged by the cascade itself. The triggering credit rejection already lowered `B`. |
| Cascade restore after approved credit arrives | System | Oldest `Rejected` purchase debits return to `Completed` while the shortfall allows. | Unchanged by restore itself. The arriving credit already raised `B`. |
| Invoice cancel of `Pending`, `Verifying` or `Delivered` | User or admin | None. | Unchanged. A cancelled bill leaves the debit in the wallet. |
| Receipt edit while `Verifying` | User or admin | None. | Unchanged. |
| Threshold sweep | System | None. | Unchanged. Below-floor and direct or inherited cascade causes are checked separately before releasing a `Blocked` account. |

## 5. Paths that must not change counted money

| Path | Why `B` stays |
|---|---|
| Estimate | No invoice, no commitment. |
| Receipt submit or edit | `Verifying` is not counted. |
| Receipt rejection before approval | No credit was recorded. |
| A1/A2/B issue alone | Issue is not settlement. |
| Grant application or retry (Docs/50 and Docs/52 §9) | Finance already delivered the grant. Attempting application or using **Continue** after application failure leaves all wallet postings intact. |
| Direct admin `Adjust` | Removed. No free Credit or Debit. |
| Admin debit of a wallet | Out of scope. |

## 6. Case B if the user does not pay, or cancels

Renewal in case B issues a `Pending` invoice with `Payable = E − B`. The grant is not delivered and no debit is written.

- **The user does not pay.** The invoice stays `Pending`. Counted `B` is unchanged. The plan is not delivered. The invoices-page badge counts this invoice. The user may later submit a receipt, or cancel. If the user starts a new Plan or TopUp issue, this unpaid `Pending` invoice is cancelled automatically and a new invoice is issued at the live amount.
- **The user cancels.** The invoice becomes `Canceled`. Counted `B` is unchanged. No grant and no debit exist. The user may start a new renewal, which issues a new invoice at the live price and live balance.
- **The user submitted a receipt, then cancels.** The invoice is `Verifying` until cancel. Cancel marks the whole invoice `Canceled` and takes the receipt out of review, so it can no longer be approved. Counted `B` is still unchanged, because `Verifying` was never counted. The next attempt needs a new invoice.
- **The admin rejects the receipt.** The invoice becomes `Failed`. No credit and no debit. The next attempt needs a new invoice.

In every unpaid or cancelled case-B path, the sequential timeline is untouched because finance never delivered a grant.

## 7. Current-code baseline, for contrast

Until this design is implemented, live behaviour differs in four money-visible ways:

1. A `Verifying` receipt is counted in `B` (Docs/15), so submitting a receipt already changes counted money.
2. A plan receipt runs settlement at submit time, so the purchase can be delivered before admin approval.
3. Admin `WalletApplication.Adjust` can credit or debit a wallet with a description.
4. There is no user invoices-list page; the payment page handles one issued invoice at a time.

The target model in this catalogue replaces those four behaviours.
