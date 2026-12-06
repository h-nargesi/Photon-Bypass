namespace PhotonBypass.Domain.Plan.Model;

/// <summary>
/// One pending first-auth activation the hourly job asks the router about
/// (Docs/39 D7): the account's username plus the axis values that name its
/// User Manager profile twin — the adapter resolves the exact
/// <c>user-profile</c> row from them, never from a date filter.
/// </summary>
public class FirstAuthQuery
{
    public string Username { get; set; } = null!;

    public short? Days { get; set; }

    public long? TrafficBytes { get; set; }

    public int? Rate { get; set; }

    public int? Burst { get; set; }
}

/// <summary>
/// The observed activation of one pending first-auth renewal (Docs/39 D7):
/// the router stamped <c>user-profile.end-time</c>, so the plan's real window
/// has started.
/// </summary>
public class FirstAuthEndTimesBinding
{
    public string Username { get; set; } = null!;

    /// <summary>The router-computed expiry: first authentication + validity.</summary>
    public DateTime EndTime { get; set; }
}
