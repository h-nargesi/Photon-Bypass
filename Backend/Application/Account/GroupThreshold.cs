using PhotonBypass.Domain.Account;

namespace PhotonBypass.Application.Account;

/// <summary>
/// The wallet owner's group threshold (Docs/28). A missing group or a null
/// threshold turns the hourly sweep off for that user and makes the purchase
/// and debt floor 0. The owner's panel status plays no part: a deactivated
/// debtor keeps the floor of their group.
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
