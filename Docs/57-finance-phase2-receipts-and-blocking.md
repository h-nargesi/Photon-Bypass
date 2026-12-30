# 57 — Finance Phase 2 receipts, wallet and blocking

> **خلاصه**: چرخهٔ رسید، ثبت اعتبار با فاکتور، آستانهٔ مؤثر و رفع مستقل علت‌های مسدودی.

## Receipt and ledger decisions

- Receipt registration records the declared Toman amount and one `Verifying` credit. The counted balance uses only `Completed` and `Rejected` rows, with `Rejected` reserved for cascade-rejected purchase debits. Registration and editing have zero effect on the balance and deliver no grant. Edit replaces evidence in place while the receipt is awaiting review.
- Within the running host, Plan and TopUp invoice issue, receipt registration, wallet settlement and receipt review share the payer's settlement gate. The invoice transition also uses a SQL compare-and-set. Issuance refuses a `Verifying` invoice and closes older unpaid invoices in the issuance transaction.
- Approval finalizes the credit and runs debt restoration. Rejection before approval changes no counted balance. Approved-credit rejection requires a completed credit on the invoice. The guarded ledger update checks that requirement in the same transaction as the invoice transition. A failed check rolls back the transition. The financial History entry, including the rejection reason, commits with the invoice and ledger.
- Admin bank deposits and gifts are approved invoice-backed credits and use the same restoration path. A deposit requires evidence and a gift has no receipt. Direct wallet adjustment is retired.

## Financial blocking

Live reads and the batched sweep resolve the effective threshold as personal override, then group floor. The blocking evaluator combines the payer's below-floor cause, a rejected purchase on the account and the inherited cascade cause. The account returns to `Active` only after all applicable causes clear. A scoped evaluation includes an account whose linked debit belongs to the affected payer even after the account's payer changes. A deactivated panel owner stays outside the financial status transitions. The payer's own panel deactivation does not erase their threshold or the balance used for active dependents.

## Delivery boundaries

The payment page supports receipt submission and replacement. The admin receipt queue supports approval, rejection with a reason and approved-credit reversal, including gifts. The invoices page, explicit invoice cancellation before top-up, and settlement of approved Plan prepayments are tracked with Phase 3. See [Docs/54](54-renewal-payment-implementation-plan.md) for phase tracking and verification.
