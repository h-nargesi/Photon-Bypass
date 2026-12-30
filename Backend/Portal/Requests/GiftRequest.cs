namespace PhotonBypass.Portal.Requests;

/// <summary>Records a gift on a target payer (Docs/51 §1.4).</summary>
public class GiftRequest
{
    public int Amount { get; set; }

    public string? Target { get; set; }
}
