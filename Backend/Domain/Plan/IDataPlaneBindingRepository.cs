using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface IDataPlaneBindingRepository : IEditableRepository<DataPlaneBindingEntity>
{
    /// <summary>
    /// The bindings of the accounts (Docs/50 phase 6): the x-ui counter anchors. Accounts
    /// without a binding have never been polled or pushed.
    /// </summary>
    Task<Dictionary<int, DataPlaneBindingEntity>> GetByAccountIds(IEnumerable<int> account_ids);

    /// <summary>The binding of one account, or null when it was never polled or pushed.</summary>
    Task<DataPlaneBindingEntity?> GetByAccount(int account_id);
}
