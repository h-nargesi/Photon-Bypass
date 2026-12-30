namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// One row of the manager/admin user list (Docs/20 phase 4, Docs/22 D7):
/// panel-user scalars (inactive users included). The VPN accounts of each
/// user load separately and nest under the row.
/// </summary>
public class UserOverviewModel
{
    /// <summary>Panel-user id — the key of the batched per-page reads (IDEAS 5: wallet balances).</summary>
    public int Id { get; set; }

    public string Username { get; set; } = null!;

    public string? Name { get; set; }

    public string? Surname { get; set; }

    public string? Email { get; set; }

    public string? Mobile { get; set; }

    public bool IsEmailValid { get; set; }

    public bool IsMobileValid { get; set; }

    /// <summary>The user-type ladder value (Docs/40). The derived capabilities follow from it.</summary>
    public PanelUserType Type { get; set; }

    /// <summary>Namespace root of the user's future VPN usernames (Docs/42); null = new-account creation frozen.</summary>
    public string? AccountPrefix { get; set; }

    public PanelUserStatus Status { get; set; }

    /// <summary>Username of the owning manager; null when independent.</summary>
    public string? Owner { get; set; }

    /// <summary>Pricing group (Docs/28). Filled for the admin list only.</summary>
    public int? GroupId { get; set; }

    public string? GroupTitle { get; set; }

    /// <summary>The personal threshold override in Toman (Docs/51 §4); null = the group floor applies.</summary>
    public int? PersonalThreshold { get; set; }

    public DateTime Created { get; set; }
}

/// <summary>
/// One VPN-account row nested under a user row (Docs/22 §3.6): account
/// scalars plus the latest plan summary joined from <c>PlanState</c>.
/// </summary>
public class UserAccountOverviewModel
{
    /// <summary>Panel username of the owner — the nesting key of the user list.</summary>
    public string Owner { get; set; } = null!;

    public int UserId { get; set; }

    public int AccountId { get; set; }

    public string Username { get; set; } = null!;

    public int RealmId { get; set; }

    public string? RealmName { get; set; }

    /// <summary>Customer-facing realm text (Docs/24 D6) — the switcher rows render it.</summary>
    public string? RealmTitle { get; set; }

    public VpnAccountStatus Status { get; set; }

    public DateTime Created { get; set; }

    // Latest plan summary (null when the account never renewed)

    /// <summary>
    /// Whether the account ever renewed (IDEAS 5). <c>PlanState.Id</c> is
    /// always the account id, so this is derived from <see cref="SimultaneousUser"/>
    /// being NOT NULL on <c>Renewal</c>: its NULL marks an account without a renewal.
    /// </summary>
    public bool HasPlan { get; set; }

    /// <summary>
    /// Docs/50 phase 5: the timeline holds a usable current grant (the AccountEntitlement
    /// join; falls back to the view test while a row has not been materialized yet).
    /// Drives the «اتمام پلن» badge, never the stored status.
    /// </summary>
    public bool HasUsablePlan { get; set; }

    /// <summary>Docs/50 D3: the grants queued behind the current one (0 without a queue).</summary>
    public int QueuedCount { get; set; }

    public byte? SimultaneousUser { get; set; }

    public DateTime? ExpirationDate { get; set; }

    public long? TrafficLimit { get; set; }

    public long? TrafficLeft { get; set; }

    public long? TrafficUsed { get; set; }

    public short? TimeLimitInDays { get; set; }

    public int? RateLimitInMeg { get; set; }

    /// <summary>Burst twin of <see cref="RateLimitInMeg"/> (Docs/37); null = no burst.</summary>
    public int? RateLimitBurstInMeg { get; set; }

    /// <summary>First-auth lifecycle of the latest renewal (Docs/39).</summary>
    public bool FirstAuth { get; set; }

    /// <summary>NULL = the first-auth activation is still pending (Docs/39 D8).</summary>
    public DateTime? ActivationDate { get; set; }

    public DateTime? LastConnectTime { get; set; }
}
