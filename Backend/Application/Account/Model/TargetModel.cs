using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Business;

namespace PhotonBypass.Application.Account.Model;

public class TargetModel
{
    public string Username { get; set; } = null!;

    public string? Fullname { get; set; }

    public string? Email { get; set; }

    /// <summary>
    /// Docs/42: namespace root of this user's future VPN usernames; null = new-account
    /// creation is frozen for them (the on-behalf first-purchase form renders it as
    /// its prepend and gates on it being set).
    /// </summary>
    public string? AccountPrefix { get; set; }
}

/// <summary>
/// One VPN account of the logged-in user (Docs/22 §3.5): the account
/// switcher and the purchase flows render this list.
/// </summary>
public class UserVpnAccountModel
{
    public int Id { get; set; }

    public string Username { get; set; } = null!;

    public int RealmId { get; set; }

    public string? RealmName { get; set; }

    /// <summary>Customer-facing realm text — the only one the UI shows (Docs/24 D6).</summary>
    public string? RealmTitle { get; set; }

    public int Status { get; set; }

    /// <summary>
    /// Derived «اتمام پلن» state (Docs/31 D2, amended Docs/50 phase 5): true when the
    /// timeline holds no usable current grant while the stored status is still Active —
    /// the AccountEntitlement join decides, the view test is only the fallback of an
    /// unmaterialized row.
    /// </summary>
    public bool PlanExhausted { get; set; }

    /// <summary>
    /// Derived «شروع نشده» state (Docs/39 D8): the latest plan is first-auth
    /// and its activation is still pending.
    /// </summary>
    public bool ActivationPending { get; set; }

    /// <summary>Docs/50 D3: the grants queued behind the current one (0 without a queue).</summary>
    public int QueuedCount { get; set; }

    public DateTime Created { get; set; }

    /// <summary>
    /// The one mapper behind every switcher-shaped account list (Docs/31 D1):
    /// login, full-info and vpn/accounts all read the same overview row.
    /// Deactivated rows are included — the switcher must offer them for a
    /// revival renewal.
    /// </summary>
    public static UserVpnAccountModel Of(UserAccountOverviewModel row)
    {
        var activation_pending = PlanStateBusiness.IsActivationPending(row.HasPlan, row.FirstAuth, row.ActivationDate);

        return new UserVpnAccountModel
        {
            Id = row.AccountId,
            Username = row.Username,
            RealmId = row.RealmId,
            RealmName = row.RealmName,
            // RealmEntity.DisplayTitle semantics (Docs/24 D6): trimmed Title, else Name
            RealmTitle = string.IsNullOrWhiteSpace(row.RealmTitle) ? row.RealmName : row.RealmTitle.Trim(),
            Status = (int)row.Status,
            PlanExhausted = row.HasPlan && !row.HasUsablePlan,
            ActivationPending = activation_pending,
            QueuedCount = row.QueuedCount,
            Created = row.Created,
        };
    }
}
