namespace PhotonBypass.Domain.Plan.Model;

/// <summary>
/// One pending first-auth activation the hourly job asks the router about
/// (Docs/39 D13): the renewal identity, username, and axis values that name its
/// User Manager profile twin.
/// </summary>
public class FirstAuthQuery
{
    public int RenewalId { get; set; }

    public string Username { get; set; } = null!;

    public short? Days { get; set; }

    public long? TrafficBytes { get; set; }

    public int? Rate { get; set; }

    public int? Burst { get; set; }

    /// <summary>The grant's connection count — part of the profile name since Docs/50 D6.</summary>
    public byte? Connections { get; set; }
}

/// <summary>
/// The observed activation of one pending first-auth renewal (Docs/39 D7):
/// the router stamped <c>user-profile.end-time</c>, so the plan's real window
/// has started.
/// </summary>
public class FirstAuthEndTimesBinding
{
    public int RenewalId { get; set; }

    public string Username { get; set; } = null!;

    /// <summary>The router-computed expiry: first authentication + validity.</summary>
    public DateTime EndTime { get; set; }
}
