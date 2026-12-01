namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// One plan purchase of the debt cascade (Docs/15 review phase, D2): the
/// purchase debit row joined with the renewed VPN account and its owner.
/// Every purchase of a user is ordered newest-first by the debit row id.
/// </summary>
public class PurchaseDebitRow
{
    public int DebitId { get; set; }

    public int Amount { get; set; }

    public int? InvoiceCode { get; set; }

    public int VpnAccountId { get; set; }

    public string Username { get; set; } = null!;

    /// <summary>Status of the VPN account at read time (inside the caller's transaction).</summary>
    public VpnAccountStatus AccountStatus { get; set; }

    /// <summary>Owner of the VPN account — not necessarily the payer (Docs/20 D4).</summary>
    public int OwnerUserId { get; set; }
}
