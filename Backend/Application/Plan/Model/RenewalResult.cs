namespace PhotonBypass.Application.Plan.Model;

public class RenewalResult
{
    /// <summary>Balance of the wallet that pays — <see cref="Payer"/>'s, not necessarily the acting user's.</summary>
    public int CurrentPrice { get; set; }

    public int? InvoiceCode { get; set; }

    /// <summary>
    /// Username of the wallet owner the invoice was issued on (Docs/29): the
    /// target user for an admin buying on their behalf, the acting user
    /// otherwise. The client opens the invoice in this user's view.
    /// </summary>
    public string? Payer { get; set; }
}
