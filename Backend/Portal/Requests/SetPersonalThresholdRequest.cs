namespace PhotonBypass.Portal.Requests;

/// <summary>
/// Sets (or clears with null) the target's personal threshold override
/// (Docs/51 §4): a set value wins over the group floor.
/// </summary>
public class SetPersonalThresholdRequest
{
    public string? Target { get; set; }

    public int? Threshold { get; set; }
}
