namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// The wire kinds of invoices (Docs/53 §2). <see cref="BankDeposit"/> and
/// <see cref="Gift"/> are admin-issued credits that start
/// <see cref="InvoiceStatus.Completed"/> and never enter the review queue;
/// they are also exempt from the single-open-invoice lock of the
/// user-issued kinds (Docs/52 D5).
/// </summary>
public enum InvoiceKind : byte
{
    TopUp = 1,

    Plan = 2,

    /// <summary>An admin-recorded bank receipt attached to a payer's invoice with evidence.</summary>
    BankDeposit = 3,

    /// <summary>Ordinary credit recorded as a gift, without a receipt.</summary>
    Gift = 4,
}
