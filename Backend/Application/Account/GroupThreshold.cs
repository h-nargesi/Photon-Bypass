using PhotonBypass.Domain.Account;

namespace PhotonBypass.Application.Account;

/// <summary>
/// The wallet owner's effective floor (Docs/28, amended Docs/51 §4 and
/// Docs/56 D4/D5): the personal override when one is set, otherwise the
/// mandatory group threshold. A NULL answer means the user belongs to no
/// group at all (the groupless admin): outside the sweep, with a purchase
/// and debt floor of 0. The owner's panel status plays no part: a
/// deactivated debtor keeps their floor.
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
