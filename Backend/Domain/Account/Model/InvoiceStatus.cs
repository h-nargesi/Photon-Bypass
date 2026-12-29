namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// The invoice lifecycle status (Docs/52 §3, Docs/56 D1) — its own enum, no
/// longer the wallet-row <see cref="BalanceStatus"/>. Stored values are
/// preserved from the shared enum era; <c>5</c> stays reserved because it is
/// <see cref="BalanceStatus.Rejected"/> (a wallet-row-only status, written by
/// the debt cascade). <see cref="Delivered"/> is the open bill of a delivered
/// credit purchase.
/// </summary>
public enum InvoiceStatus : byte
{
    Pending = 0,
    Completed = 1,
    Failed = 2,
    Canceled = 3,
    Verifying = 4,

    // 5 reserved: BalanceStatus.Rejected never applies to an invoice.

    /// <summary>
    /// Credit renewal was delivered and its debt is still unpaid (Docs/52 §3:
    /// a bill — the purchase ran, the amount is still due).
    /// </summary>
    Delivered = 6,
}
