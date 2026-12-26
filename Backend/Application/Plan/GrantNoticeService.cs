using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;
using Serilog;

namespace PhotonBypass.Application.Plan;

class GrantNoticeService(
    Lazy<IVpnAccountRepository> account_repo,
    Lazy<IPanelUserRepository> panel_user_repo,
    IHistoryRepository history_repo,
    Lazy<IEmailService> email_srv,
    Lazy<ISocialMediaService> social_srv) : IGrantNoticeService
{
    /// <summary>Upper bound of concurrent sends (SMTP connections) — the monitoring service's cap.</summary>
    private const int MaxConcurrentNotifications = 4;

    private Lazy<IVpnAccountRepository> AccountRepo { get; } = account_repo;
    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;
    private IHistoryRepository HistoryRepo { get; } = history_repo;
    private Lazy<IEmailService> EmailSrv { get; } = email_srv;
    private Lazy<ISocialMediaService> SocialSrv { get; } = social_srv;

    public async Task NotifyStartedAsync(IReadOnlyList<RenewalEntity> grants)
    {
        if (grants.Count == 0) return;

        // Docs/22 §3.7: the warning channels live on the owner panel user — one batched
        // lookup each, never per-grant
        var accounts = await AccountRepo.Value.GetActiveAccounts(grants.Select(grant => grant.VpnAccountId).Distinct());
        var owners = await PanelUserRepo.Value.GetActiveUsers(accounts.Values.Select(account => account.UserId).Distinct());

        using var throttle = new SemaphoreSlim(MaxConcurrentNotifications);

        var dispatches = new List<(HistoryEntity History, Task Send)>();

        foreach (var grant in grants)
        {
            if (!accounts.TryGetValue(grant.VpnAccountId, out var account))
            {
                Log.Warning("Next-grant notice skipped — the grant's account is not active: renewal-id={0}, account-id={1}",
                    grant.Id, grant.VpnAccountId);
                continue;
            }

            if (!owners.TryGetValue(account.UserId, out var owner))
            {
                Log.Warning("Next-grant notice skipped — the owner is not active: account-id={0}, user-id={1}",
                    account.Id, account.UserId);
                continue;
            }

            // the notice rides the account's warning channel, so its opt-out applies
            if (!account.SendWarning) continue;

            var plan_title = grant.GetPlanTitle();

            Func<Task>? send = ResolveSend(owner, account, plan_title);

            if (send == null)
            {
                Log.Warning("No reachable channel for the next-grant notice: account-id={0}, user={1}",
                    account.Id, account.Username);
                continue;
            }

            var history = StartedHistory(owner, account, plan_title);

            dispatches.Add((history, Dispatch(send)));
        }

        try
        {
            await Task.WhenAll(dispatches.Select(dispatch => dispatch.Send));
        }
        catch
        {
            // per-dispatch failures are reported below; a failing send must never fail the caller
        }

        var history_list = new List<HistoryEntity>();

        foreach (var (history, send) in dispatches)
        {
            if (send.IsCompletedSuccessfully)
            {
                history_list.Add(history);
            }
            else if (send.IsFaulted)
            {
                Log.Warning(send.Exception, "Next-grant notice failed: account-id={0}, user={1}",
                    history.VpnAccountId, history.Target);
            }
        }

        if (history_list.Count > 0)
        {
            await HistoryRepo.Save(history_list);
        }

        async Task Dispatch(Func<Task> send)
        {
            await throttle.WaitAsync();

            try
            {
                await send();
            }
            finally
            {
                throttle.Release();
            }
        }
    }

    /// <summary>
    /// Social-first with the email fallback (Docs/22 D5, the finish-service warning's rule): an
    /// account the configured channel can reach gets the notice there, a failing social send goes
    /// out by email when the owner carries one; null when no channel can reach the owner.
    /// </summary>
    private Func<Task>? ResolveSend(PanelUserEntity owner, VpnAccountEntity account, string plan_title)
    {
        if (SocialSrv.Value.Supports(owner))
        {
            return async () =>
            {
                try
                {
                    await SocialSrv.Value.NextGrantStarted(owner, account.Username, plan_title);
                }
                catch (Exception social_error)
                {
                    if (owner.EmailAddress == null) throw;

                    Log.Warning(social_error, "Social next-grant notice failed, falling back to email: owner-id={0}", owner.Id);

                    await EmailSrv.Value.NextGrantStarted(owner.Fullname, account.Username, owner.EmailAddress, plan_title);
                }
            };
        }

        return owner.EmailAddress == null
            ? null
            : () => EmailSrv.Value.NextGrantStarted(owner.Fullname, account.Username, owner.EmailAddress, plan_title);
    }

    private static HistoryEntity StartedHistory(PanelUserEntity owner, VpnAccountEntity account, string plan_title)
    {
        return new HistoryEntity
        {
            Target = owner.Id,
            VpnAccountId = account.Id,
            Category = EventCategory.Renewal,
            Type = EventType.Information,
            Title = "شروع پلن بعدی",
            Description = "پلن بعدی شما شروع شد.",
            Value = plan_title,
        };
    }
}
