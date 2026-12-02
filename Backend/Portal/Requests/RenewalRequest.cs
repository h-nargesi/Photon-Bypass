namespace PhotonBypass.Portal.Requests;

public class RenewalRequest
{
    /// <summary>VPN account being renewed (Docs/22 target contract); null on new-account requests.</summary>
    public int? AccountId { get; set; }

    /// <summary>User-level target username (manager on-behalf flows).</summary>
    public string? Target { get; set; }

    public byte? SimultaneousUserCount { get; set; }

    public short? Days { get; set; }

    public short? Gigabytes { get; set; }

    /// <summary>The re-picked realm on a stale renewal (Docs/22 D6).</summary>
    public int? RealmId { get; set; }
}
