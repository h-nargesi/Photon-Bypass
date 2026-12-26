using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using Serilog;

namespace PhotonBypass.Application.Plan;

class GrantPushService(
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IVpnAccountRepository> account_repo,
    Lazy<IAccountRadiusSyncService> account_radius_srv,
    Lazy<IAccountEntitlementService> entitlement_srv) : IGrantPushService
{
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IVpnAccountRepository> AccountRepo { get; } = account_repo;
    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;
    private Lazy<IAccountEntitlementService> EntitlementSrv { get; } = entitlement_srv;

    public async Task PushEligibleAccounts(IEnumerable<int>? only_accounts = null)
    {
        var account_ids = await RenewalRepo.Value.GetLiveGrantAccountIds();

        if (only_accounts != null)
        {
            var mask = only_accounts.ToHashSet();
            account_ids = [.. account_ids.Where(mask.Contains)];
        }

        if (account_ids.Count == 0) return;

        var accounts = (await AccountRepo.Value.GetAll()).Where(account => account_ids.Contains(account.Id));

        foreach (var account in accounts)
        {
            try
            {
                await PushEligible(account);
            }
            catch (Exception error)
            {
                // one account's data plane failing never stops the others; its grants keep
                // AppliedAt NULL and the next run retries them
                Log.Error(error, "GrantPushService failed for account {AccountId} ({Username})", account.Id, account.Username);
            }
        }
    }

    public async Task<int> PushEligible(VpnAccountEntity account)
    {
        // a suspended or debt-blocked account is not served; its grants wait
        if (account.Status != VpnAccountStatus.Active) return 0;

        var rows = await RenewalRepo.Value.GetTimelineByAccount(account.Id);

        // the legacy head's assignments are the previous release's business: while it is
        // current nothing sequential is pushed, and its component rows stay on the router.
        // Once the timeline moved past it, the sequential grants follow the rule.
        if (rows.Any(row => row.State == null))
        {
            var current_id = (await EntitlementSrv.Value.EvaluateAccount(account.Id)).Current?.Id;

            if (current_id == null || rows.First(row => row.Id == current_id).State == null) return 0;
        }

        // retire the assignments of grants the panel shows ended — once, marked by clearing
        // nothing: a retired row keeps AppliedAt, so the retirement is repeated harmlessly
        // (removing an absent assignment removes nothing)
        var kept = rows.Where(row => row.State is RenewalState.Queued or RenewalState.Active && row.AppliedAt != null).ToList();

        foreach (var ended in rows.Where(row => row.State is RenewalState.Consumed or RenewalState.Expired && row.AppliedAt != null))
        {
            await AccountRadiusSrv.Value.RetireGrant(account, ended, kept);
        }

        var live = rows.Where(row => row.State is RenewalState.Queued or RenewalState.Active)
            .OrderBy(row => row.Id)
            .ToList();

        var pushed = 0;
        var ahead_applied = true;

        for (var i = 0; i < live.Count; i++)
        {
            var grant = live[i];
            var is_head = i == 0;

            // the rule: the head, or a first-auth grant whose every predecessor is applied
            var eligible = is_head || (grant.FirstAuth && ahead_applied);

            if (grant.AppliedAt == null && eligible)
            {
                await AccountRadiusSrv.Value.SyncUserAndActive(account, grant);
                await RenewalRepo.Value.MarkApplied(grant.Id, DateTime.Now);
                grant.AppliedAt = DateTime.Now;
                pushed++;

                Log.Information("GrantPushService pushed grant {RenewalId} of {Username} ({Role})",
                    grant.Id, account.Username, is_head ? "head" : "first-auth ahead of time");
            }

            ahead_applied = ahead_applied && grant.AppliedAt != null;

            // nothing behind an unapplied grant can be eligible
            if (!ahead_applied) break;
        }

        return pushed;
    }
}
