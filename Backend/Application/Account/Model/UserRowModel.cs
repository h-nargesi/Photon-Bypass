using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Tools;
using System.Text.Json.Serialization;

namespace PhotonBypass.Application.Account.Model;

/// <summary>API row of the management user list (Docs/20 phase 4, Docs/22 §3.6).</summary>
public class UserRowModel
{
    public string Username { get; set; } = null!;

    public string? Name { get; set; }

    public string? Surname { get; set; }

    public string? Email { get; set; }

    public string? Mobile { get; set; }

    public bool IsEmailValid { get; set; }

    public bool IsMobileValid { get; set; }

    /// <summary>The user-type ladder value (Docs/40). The client renders the derived booleans, never the ladder itself.</summary>
    public PanelUserType Type { get; set; }

    /// <summary>Namespace root of the user's future VPN usernames (Docs/42); null = new-account creation frozen.</summary>
    public string? AccountPrefix { get; set; }

    /// <summary>Docs/40 D5: may renew its own accounts and run its own wallet (Type ≥ Customer).</summary>
    public bool CanRenew { get; set; }

    /// <summary>Docs/40 D5 + Docs/42: may buy new VPN accounts (Type ≥ AccountCreator and a set account prefix).</summary>
    public bool CanCreateAccount { get; set; }

    public PanelUserStatus Status { get; set; }

    public string? Owner { get; set; }

    /// <summary>Pricing group (Docs/28). Omitted for a manager.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? GroupId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupTitle { get; set; }

    /// <summary>
    /// The personal threshold override in Toman (Docs/51 §4, Docs/56 D5),
    /// admin only: a set value wins over the group floor. Omitted for
    /// managers and for users without an override.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PersonalThreshold { get; set; }

    /// <summary>
    /// Counted wallet balance in Toman (Docs/15 note 4, Docs/35), admin only
    /// (IDEAS 5 D2, Docs/20 §3 — a manager never sees a wallet): the key is
    /// omitted from the payload for managers and for a user without wallet rows.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Balance { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime Created { get; set; }

    public string CreatedTitle { get; set; } = null!;

    /// <summary>VPN accounts of the user (Docs/22 D2), nested under the row.</summary>
    public IList<UserAccountRowModel> Accounts { get; set; } = [];
}

/// <summary>One VPN account nested under a management user row (Docs/22 D12).</summary>
public class UserAccountRowModel
{
    public int Id { get; set; }

    public string Username { get; set; } = null!;

    public int RealmId { get; set; }

    public string? RealmName { get; set; }

    public VpnAccountStatus Status { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime Created { get; set; }

    // Latest plan summary (null when the account never renewed)

    /// <summary>Whether the account ever renewed (IDEAS 5): false → the card prints «بدون پلن».</summary>
    public bool HasPlan { get; set; }

    /// <summary>Derived «اتمام پلن» state (Docs/31 D2) — time or traffic spent, status still Active.</summary>
    public bool PlanExhausted { get; set; }

    /// <summary>Derived «شروع نشده» state (Docs/39 D8) — first-auth activation still pending.</summary>
    public bool ActivationPending { get; set; }

    public byte? SimultaneousUser { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime? ExpirationDate { get; set; }

    /// <summary>Traffic figures are bytes on the wire; the client picks the display unit (Docs/24 D8).</summary>
    public long? TrafficLimit { get; set; }

    public long? TrafficLeft { get; set; }

    public long? TrafficUsed { get; set; }

    /// <summary>Length of the latest renewal in days; null on the settled renewal = unlimited time (IDEAS 1).</summary>
    public short? TimeLimitInDays { get; set; }

    public int? RateLimitInMeg { get; set; }

    /// <summary>Burst twin of <see cref="RateLimitInMeg"/> (Docs/37); null = no burst. Not rendered yet.</summary>
    public int? RateLimitBurstInMeg { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime? LastConnectTime { get; set; }
}
