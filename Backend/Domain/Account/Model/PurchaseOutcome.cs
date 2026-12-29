namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// The purchase outcome stored on <c>Invoice.PurchaseOutcome</c> (Docs/52 §3,
/// Docs/56 D2) — independent of the payment status: a receipt decision changes
/// the payment status, this column records what became of the purchase
/// itself. NULL (unset) means an unexecuted purchase, a non-purchase invoice,
/// or a pre-finance invoice (the Docs/55 §3 cohorts are never stamped).
/// </summary>
public enum PurchaseOutcome : byte
{
    /// <summary>Finance recorded the grant (the purchase was delivered).</summary>
    Delivered = 0,

    /// <summary>An approved prepayment added wallet credit without a purchase.</summary>
    CreditOnly = 1,

    /// <summary>The admin rejected a delivered purchase (the debit leaves the counted balance).</summary>
    Rejected = 2,
}
