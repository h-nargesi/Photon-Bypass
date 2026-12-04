namespace PhotonBypass.Portal.Requests;

/// <summary>
/// Quote or renewal request (Docs/29). Only the axes the chosen plan
/// constrains have to carry a value; the application refuses a missing one
/// with a user-facing message. The purchase target is the account being
/// renewed — there is no user-level target on this request, except an
/// account-less estimate (a first purchase), where <see cref="Target"/>
/// names the on-behalf owner.
/// </summary>
public class RenewalRequest
{
    /// <summary>VPN account being renewed (Docs/22 target contract); null on new-account requests.</summary>
    public int? AccountId { get; set; }

    /// <summary>The re-picked realm: on a stale renewal (Docs/22 D6), on every account-less estimate.</summary>
    public int? RealmId { get; set; }

    /// <summary>On-behalf owner of an account-less estimate (Docs/22 D9); null buys for the acting user.</summary>
    public string? Target { get; set; }

    public byte? SimultaneousUserCount { get; set; }

    public short? Days { get; set; }

    public short? Gigabytes { get; set; }

    /// <summary>Bandwidth limit in Mbps.</summary>
    public int? Bandwidth { get; set; }

    /// <summary>Chosen pricing plan; null means the pricing group must offer exactly one.</summary>
    public int? PlanId { get; set; }
}
