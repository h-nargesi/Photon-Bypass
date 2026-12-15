using System.Globalization;
using System.Text.Json.Serialization;
using tik4net.Objects;

namespace PhotonBypass.Mikrotik.Radius.Model;

[TikEntity("/user-manager/user-profile")]
public class UserProfileModel
{
    [JsonPropertyName("id")]
    [TikProperty(".id", IsReadOnly = true, IsMandatory = true)]
    public string? Id { get; private set; }

    [JsonPropertyName("user")]
    [TikProperty("user", IsMandatory = true)]
    public string Username { get; set; } = null!;

    [JsonPropertyName("profile")]
    [TikProperty("profile", IsMandatory = true)]
    public string Profile { get; set; } = null!;

    /// <summary>
    /// The router's raw <c>end-time</c>: a started profile answers a real date,
    /// a waiting first-auth profile answers the literal string
    /// <c>not-yet-running</c> (probed on the test VM, Docs/39 §probe) — so the
    /// property stays a string and every date consumer parses it through
    /// <see cref="EndTimeAsDate"/>; a <c>DateTime?</c> binding throws on the
    /// waiting value.
    /// </summary>
    [JsonPropertyName("end-time")]
    [TikProperty("end-time", IsReadOnly = true)]
    public string? EndTime { get; set; }

    [JsonPropertyName("state")]
    [TikProperty("state", IsReadOnly = true)]
    public string? State { get; set; }

    [JsonPropertyName("comment")]
    [TikProperty("comment", IsReadOnly = true)]
    public string? Comment { get; set; }

    /// <summary>
    /// The parsed expiry — the first authentication + validity; null while the
    /// first-auth profile still waits (Docs/39 D7).
    /// </summary>
    public DateTime? EndTimeAsDate()
    {
        return DateTime.TryParse(EndTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end_time)
            ? end_time
            : null;
    }
}