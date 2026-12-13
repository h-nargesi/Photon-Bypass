using System.Text.Json.Serialization;

namespace PhotonBypass.Xui.WebService;

/// <summary>
/// x-ui client payload as carried inside the inbound `settings` JSON string.
/// Contract code-verified from the alireza0/x-ui source at tags v1.12.0 AND
/// v1.14.0 (identical for every endpoint this panel uses — web/controller/api.go,
/// web/controller/inbound.go, database/model/model.go): `totalGB` is bytes
/// with 0 = unlimited, `expiryTime` is a unix-ms epoch with 0 = never
/// (negative = start on first use), `id` is the client UUID. Statistics are
/// keyed by email and survive UUID changes.
/// </summary>
public class XuiClientModel
{
    [JsonPropertyName("email")]
    public required string Email { get; set; }

    [JsonPropertyName("id")]
    public required string Uuid { get; set; }

    [JsonPropertyName("enable")]
    public bool Enable { get; set; } = true;

    [JsonPropertyName("totalGB")]
    public long TotalTrafficBytes { get; set; }

    [JsonPropertyName("expiryTime")]
    public long ExpiryTime { get; set; }

    [JsonPropertyName("limitIp")]
    public int LimitIp { get; set; }

    /// <summary>
    /// Docs/46 D5: the subscription link id. x-ui's updateClient replaces the
    /// stored settings client with the payload's raw client object — a field
    /// the payload does not carry is wiped, and the statistics row survives
    /// keyed by email — so this model must round-trip every field the panel
    /// ever writes back. Callers that push a freshly built client echo the
    /// live values (XuiEncoding.BuildClient); a null stays null on the
    /// read-only paths that never send this model.
    /// </summary>
    [JsonPropertyName("subId")]
    public string? SubId { get; set; }

    [JsonPropertyName("tgId")]
    public string? TgId { get; set; }

    [JsonPropertyName("flow")]
    public string? Flow { get; set; }

    /// <summary>x-ui's periodic traffic reset in days (0 = never — the only value this panel writes).</summary>
    [JsonPropertyName("reset")]
    public int? Reset { get; set; }
}

public class XuiClientTrafficModel
{
    public required string Email { get; set; }

    public long Up { get; set; }

    public long Down { get; set; }

    public long Total => Up + Down;
}

/// <summary>
/// One entry of `POST xui/API/inbounds/onlines`: the client email plus its
/// online IPs mapped to the last-seen unix timestamp (seconds per the
/// v1.14.0 OpenAPI; the value is not interpreted by this panel).
/// </summary>
public class XuiOnlineClientModel
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = null!;

    [JsonPropertyName("ips")]
    public Dictionary<string, long> Ips { get; set; } = [];
}
