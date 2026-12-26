using PhotonBypass.Domain.Account.Entity;

namespace PhotonBypass.Application.Plan;

/// <summary>
/// The Docs/50 D8 push rule (2026-12-26): a live grant whose <c>AppliedAt</c> is NULL is
/// pushed to its data plane when it is the head, or when it is first-auth and every grant
/// ahead of it is applied. The settlement, the hourly transition run and the x-ui collector
/// all call it; a failed push leaves <c>AppliedAt</c> NULL and the next run retries it.
/// </summary>
public interface IGrantPushService
{
    /// <summary>Applies the rule to one account. Answers how many grants were pushed.</summary>
    Task<int> PushEligible(VpnAccountEntity account);

    /// <summary>Applies the rule to every account that holds a live sequential grant.</summary>
    Task PushEligibleAccounts(IEnumerable<int>? only_accounts = null);
}
