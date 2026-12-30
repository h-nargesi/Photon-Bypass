namespace PhotonBypass.Portal.Requests;

/// <summary>
/// Rejects a receipt — awaiting review or a previously approved credit —
/// with the mandatory reason (Docs/51 §1.5/§6).
/// </summary>
public class RejectReceiptRequest
{
    public int Code { get; set; }

    public string? Reason { get; set; }
}
