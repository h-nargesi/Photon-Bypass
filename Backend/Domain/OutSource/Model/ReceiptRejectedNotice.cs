namespace PhotonBypass.Domain.OutSource.Model;

/// <summary>
/// Payload of the receipt-rejected notice (Docs/15 review phase, D9): the
/// rejected amount, the resulting balance and the VPN accounts the debt
/// cascade blocked — carried by the social channel and the email alike.
/// </summary>
public class ReceiptRejectedNotice
{
    public int Amount { get; set; }

    public int InvoiceCode { get; set; }

    public int Balance { get; set; }

    public List<string> BlockedUsernames { get; set; } = [];
}
