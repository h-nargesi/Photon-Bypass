namespace PhotonBypass.Portal.Requests;

/// <summary>First-purchase payload (Docs/22 D9): realm + username + plan.</summary>
public class NewAccountRequest
{
    /// <summary>User-supplied VPN username; null = accept the D3 system suggestion.</summary>
    public string? Username { get; set; }

    /// <summary>On-behalf owner username (Docs/20); null = the acting user themself.</summary>
    public string? Target { get; set; }

    public int? RealmId { get; set; }

    public byte? SimultaneousUserCount { get; set; }

    public short? Days { get; set; }

    public short? Gigabytes { get; set; }

    /// <summary>Bandwidth limit in Mbps.</summary>
    public int? Bandwidth { get; set; }

    /// <summary>Chosen pricing plan; null means the pricing group must offer exactly one.</summary>
    public int? PlanId { get; set; }
}
