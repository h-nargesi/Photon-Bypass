using PhotonBypass.Domain.Account;

namespace PhotonBypass.Application.Account;

/// <summary>
/// The wallet owner's group threshold (Docs/28). A null group or a null
/// threshold turns the hourly sweep off for that user and makes the purchase
/// and debt floor 0.
/// </summary>
public interface IGroupThreshold
{
    Task<int?> SweepThreshold(int? group_id);

    Task<int> PurchaseFloor(int? group_id);
}

class GroupThreshold(IUserGroupRepository groups) : IGroupThreshold
{
    private IUserGroupRepository Groups { get; } = groups;

    public async Task<int?> SweepThreshold(int? group_id)
    {
        if (group_id == null) return null;

        var group = await Groups.GetById(group_id.Value);

        return group?.Threshold;
    }

    public async Task<int> PurchaseFloor(int? group_id) =>
        await SweepThreshold(group_id) ?? 0;
}
