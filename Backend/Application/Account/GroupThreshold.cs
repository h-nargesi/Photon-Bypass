using PhotonBypass.Domain.Account;

namespace PhotonBypass.Application.Account;

/// <summary>
/// The wallet owner's effective group threshold (Docs/28, amended Docs/56 D4).
/// The threshold is mandatory on every group, so a NULL answer means the user
/// belongs to no group at all (the groupless admin): outside the sweep, with
/// a purchase and debt floor of 0. The owner's panel status plays no part: a
/// deactivated debtor keeps the floor of their group. The personal override
/// (<c>PanelUser.PersonalThreshold</c>) joins this read with the phases that
/// consume it (Docs/54 Phase 2).
/// </summary>
public interface IGroupThreshold
{
    Task<int?> ThresholdOf(int user_id);

    Task<int> PurchaseFloor(int user_id);
}

class GroupThreshold(IUserGroupRepository groups) : IGroupThreshold
{
    private IUserGroupRepository Groups { get; } = groups;

    public Task<int?> ThresholdOf(int user_id) => Groups.GetThresholdOfUser(user_id);

    public async Task<int> PurchaseFloor(int user_id) => await ThresholdOf(user_id) ?? 0;
}
