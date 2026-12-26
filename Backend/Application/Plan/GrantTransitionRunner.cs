using PhotonBypass.Domain.Plan;

namespace PhotonBypass.Application.Plan;

class GrantTransitionRunner(Lazy<IGrantTransitionService> transition_srv) : IGrantTransitionRunner
{
    public Task RunForAccounts(IReadOnlyCollection<int> account_ids)
    {
        return account_ids.Count == 0 ? Task.CompletedTask : transition_srv.Value.Run(account_ids);
    }
}
