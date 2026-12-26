namespace PhotonBypass.Domain.Plan;

/// <summary>
/// Runs the grant transitions and the push rule for a set of accounts (Docs/50 D7/D8 as
/// amended 2026-12-26). The x-ui collector calls it after every poll, so an x-ui boundary
/// costs at most one poll interval; the hourly job runs the same pass for every account.
/// </summary>
public interface IGrantTransitionRunner
{
    Task RunForAccounts(IReadOnlyCollection<int> account_ids);
}
