using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Management;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Timeline;
using Quartz;
using Serilog;
namespace PhotonBypass.Application.Management;

internal class AccountMonitoringService(
    Lazy<IPanelUserRepository> panel_user_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    IHistoryRepository history_repo,
    Lazy<IPlanUsageReader> plan_usage_reader,
    Lazy<IAccountEntitlementService> entitlement_srv,
    Lazy<IAccountEntitlementRepository> entitlement_repo,
    Lazy<IEmailService> email_srv,
    Lazy<ISocialMediaService> social_srv,
    Lazy<IAccountRadiusSyncService> account_radius_srv)
    : IAccountMonitoringService
{
    /// <summary>Upper bound of concurrent warning sends (SMTP connections).</summary>
    private const int MaxConcurrentNotifications = 4;

    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;
    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;
    private IHistoryRepository HistoryRepo { get; } = history_repo;
    private Lazy<IPlanUsageReader> PlanUsageReader { get; } = plan_usage_reader;
    private Lazy<IAccountEntitlementService> EntitlementSrv { get; } = entitlement_srv;
    private Lazy<IAccountEntitlementRepository> EntitlementRepo { get; } = entitlement_repo;
    private Lazy<IEmailService> EmailSrv { get; } = email_srv;
    private Lazy<ISocialMediaService> SocialSrv { get; } = social_srv;
    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;

    public async Task InactiveAbandonedUsers(IEnumerable<PlanStateEntity> plan_state_list)
    {
        var now = DateTime.Now;

        var usage_dictionary = await PlanUsageReader.Value.GetUsage(plan_state_list.Select(plan => plan.Id));

        // Docs/50 phase 5: abandonment means no usable grant left — the
        // materialized entitlement rows say it (the hourly materializer runs
        // before the monitoring in JobInterval). A row that was never
        // materialized is NOT abandoned (the safe default); an account without
        // a renewal never had a plan and keeps today's behaviour.
        var entitlements = (await EntitlementRepo.Value.GetAll()).ToDictionary(row => row.Id);

        var abandoned_list = plan_state_list
            .Where(plan => plan.RenewalId != null &&
                           entitlements.TryGetValue(plan.Id, out var entitlement) &&
                           entitlement.CurrentGrantId == null)
            .ToList();

        if (abandoned_list.Count < 1) return;

        // Docs/22 D12: the abandonment lifecycle is per VPN account — the
        // owner panel user keeps portal access and can buy a new account
        var accounts = await VpnAccountRepo.Value.GetActiveAccounts(abandoned_list.Select(plan => plan.Id));

        var deactivate_list = new List<string>();
        var remove_list = new List<string>();
        var history_list = new List<HistoryEntity>();
        var deactivate_account_ids = new List<int>();
        var remove_account_ids = new List<int>();

        foreach (var plan in abandoned_list)
        {
            if (!accounts.TryGetValue(plan.Id, out var account))
            {
                Log.Fatal(
                    "The VPN account '{0}' is in the plan-state view but not found in 'VpnAccountRepository'. account-id: {1}",
                    plan.Username, plan.Id);
                continue;
            }

            var last_activity = usage_dictionary.GetValueOrDefault(plan.Id)?.LastActiveTime ?? plan.LastConnectTime;

            var expired_days = account.IsReachedMaxInactivityDaysToDisable(last_activity);
            if (expired_days <= 0)
            {
                continue;
            }

            expired_days = account.IsReachedMaxInactivityDaysToDelete(last_activity);
            if (expired_days > 0)
            {
                Log.Information(
                    "The VPN account '{0}' was deactivated after abandonment: ExpiredTime={1} days, ExpirationDate={2}, TrafficLimit={3}, TrafficUsed={4}",
                    plan.Username, expired_days, plan.ExpirationDate, plan.TrafficLimit, plan.TrafficUsed);
                remove_list.Add(account.Username);
                remove_account_ids.Add(account.Id);

                continue;
            }

            deactivate_list.Add(account.Username);

            Log.Information(
                "The VPN account '{0}' was suspended after abandonment: ExpiredTime={1} days, ExpirationDate={2}, TrafficLimit={3}, TrafficUsed={4}",
                plan.Username, expired_days, plan.ExpirationDate, plan.TrafficLimit, plan.TrafficUsed);

            history_list.Add(new HistoryEntity
            {
                Target = plan.UserId,
                VpnAccountId = plan.Id,
                Category = EventCategory.Security,
                Type = EventType.Warning,
                Title = "غیرفعال",
                // the abandonment suspend: the plan is exhausted and the user stayed
                // away past the inactivity threshold (AccountBusiness.MaxDaysDeactivatePlanToDisable)
                Description = "اکانت شما به علت اتمام پلن و عدم استفاده مجدد غیرفعال شد.",
                Value = DayHour((int)expired_days) + " گذشته",
            });
        }

        if (remove_account_ids.Count > 0)
        {
            await VpnAccountRepo.Value.SetStatus(remove_account_ids, VpnAccountStatus.Deactivated);
        }

        var task = HistoryRepo.Save(history_list);

        if (remove_list.Count > 0)
        {
            await AccountRadiusSrv.Value.RemoveUsers(remove_list);
        }

        if (deactivate_list.Count > 0)
        {
            await AccountRadiusSrv.Value.DeactivateUsers(deactivate_list);
        }

        await task;
    }

    public async Task NotifSendServices(IEnumerable<PlanStateEntity> plan_states)
    {
        var now = DateTime.Now;

        // Docs/50 D13: the finish-service warning fires for the end of the
        // WHOLE queue — the current grant finishing with nothing queued behind
        // it. Bulk filter on the materialized entitlement rows (the hourly
        // materializer runs before the monitoring); the percents evaluate per
        // candidate, fresh through the timeline engine.
        var entitlements = (await EntitlementRepo.Value.GetAll()).ToDictionary(row => row.Id);

        var finishing_list = new List<(PlanStateEntity Plan, GrantView Current)>();

        foreach (var plan in plan_states.Where(plan => plan.RenewalId != null))
        {
            if (entitlements.GetValueOrDefault(plan.Id) is not { CurrentGrantId: not null, QueuedCount: 0 })
            {
                continue;
            }

            var evaluation = await EntitlementSrv.Value.EvaluateAccount(plan.Id);

            // Docs/39 D8: a pending first-auth grant has no countdown — its
            // stored date is the activation deadline, not a consumption window
            if (evaluation.Current is { } current && current.IsFinishing(now))
            {
                finishing_list.Add((plan, current));
            }
        }

        var plan_state_list = finishing_list.Select(item => item.Plan).ToArray();
        var account_ids = plan_state_list.Select(x => x.Id).ToList();
        var accounts = await VpnAccountRepo.Value.GetActiveAccounts(account_ids);

        // Docs/22 §3.7: the warning channels live on the owner panel user —
        // one batched lookup, never per-account
        var owners = await PanelUserRepo.Value.GetActiveUsers(
            accounts.Values.Select(account => account.UserId).Distinct());

        // cap of concurrent SMTP connections: the SMTP server (and the send
        // timeout) must not see one connection per finishing account
        using var throttle = new SemaphoreSlim(MaxConcurrentNotifications);

        var dispatches = new List<(VpnAccountEntity Account, PanelUserEntity Owner, HistoryEntity History, Task Send)>();

        foreach (var (plan, current) in finishing_list)
        {
            if (!accounts.TryGetValue(plan.Id, out var account))
            {
                Log.Warning("The id ({0}) not found in VPN accounts; skipped warning for this plan.", plan.Id);
                continue;
            }

            if (!owners.TryGetValue(account.UserId, out var owner))
            {
                Log.Warning("The owner of VPN account {0} (user-id={1}) is not active; skipped warning.",
                    plan.Username, account.UserId);
                continue;
            }

            if (account.OverWarningTime())
            {
                continue;
            }

            // Docs/50 D3: the current grant's own remaining — the queue behind it is
            // empty, so the current grant IS the whole remaining service
            var remains_title = GrantTitles.RemainsTitle(current, now);

            Log.Information("The VPN account '{0}' is going to finish plan (x{1}, {2})",
                plan.Username, plan.SimultaneousUser, remains_title);

            if (!account.SendWarning)
            {
                continue;
            }

            // social-first (D5): an account the configured channel can reach
            // gets the alert there instead of the email below — Supports
            // answers false for the no-op channel, so a fresh install keeps
            // the email path
            if (SocialSrv.Value.Supports(owner))
            {
                dispatches.Add((account, owner, WarnHistory(plan, remains_title), Dispatch(
                    () => SendFinishServiceAlert(owner, plan.Username, plan, remains_title))));

                continue;
            }

            if (owner.EmailAddress != null)
            {
                dispatches.Add((account, owner, WarnHistory(plan, remains_title), Dispatch(
                    () => EmailSrv.Value.FinishServiceAlert(
                        owner.Fullname, plan.Username, owner.EmailAddress, plan.GetPlanTitle(), remains_title ?? string.Empty))));

                continue;
            }

            // stamp-after-success: an account without a reachable channel must
            // not be stamped either — the hourly rerun would skip it forever.
            // No history either: writing one for every finishing plan on every
            // hourly run spammed History for accounts that got no message.
            Log.Warning("No reachable channel for finishing-plan warning: account-id={0}, user={1}",
                account.Id, plan.Username);
        }

        try
        {
            await Task.WhenAll(dispatches.Select(dispatch => dispatch.Send));
        }
        catch
        {
            // per-dispatch failures are reported below; a failing send must
            // never fail the whole hourly JobInterval
        }

        var warned_account_ids = new List<int>();
        var history_list = new List<HistoryEntity>();

        foreach (var (account, owner, history, send) in dispatches)
        {
            if (send.IsCompletedSuccessfully)
            {
                // stamp only after success: a failed account stays unstamped
                // so the next hourly run retries it naturally
                warned_account_ids.Add(account.Id);
                history_list.Add(history);
            }
            else if (send.IsFaulted)
            {
                Log.Warning(send.Exception, "Finish-service notification failed: account-id={0}, user={1}",
                    account.Id, account.Username);
            }
        }

        if (warned_account_ids.Count > 0)
        {
            await VpnAccountRepo.Value.UpdateWarningTimes(warned_account_ids);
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
    /// Social-first finish-service alert with a delivery fallback: when the
    /// social send fails and the owner carries a validated email, the same
    /// warning goes out by email so a dead chat does not silence the account.
    /// Either channel succeeding satisfies the stamp-after-success contract;
    /// both failing leaves the account unstamped for the hourly retry.
    /// </summary>
    private async Task SendFinishServiceAlert(PanelUserEntity owner, string vpn_username, PlanStateEntity plan, string? remains_title)
    {
        remains_title ??= string.Empty;

        try
        {
            await SocialSrv.Value.FinishServiceAlert(owner, plan.GetPlanTitle(), remains_title);
        }
        catch (Exception social_error)
        {
            if (owner.EmailAddress == null) throw;

            Log.Warning(social_error, "Social finish-service alert failed, falling back to email: owner-id={0}", owner.Id);

            await EmailSrv.Value.FinishServiceAlert(
                owner.Fullname, vpn_username, owner.EmailAddress, plan.GetPlanTitle(), remains_title);
        }
    }

    private static HistoryEntity WarnHistory(PlanStateEntity plan, string? remains_title)
    {
        // recorded only when a warning is actually dispatched: writing it for
        // every finishing plan on every hourly run spammed History for
        // accounts with no reachable channel (the throttle only stamps when a
        // message goes out)
        return new HistoryEntity
        {
            Target = plan.UserId,
            VpnAccountId = plan.Id,
            Category = EventCategory.Renewal,
            Type = EventType.Warning,
            Title = "پایان پلن",
            Description = "اخطار پایان پلن.",
            Value = remains_title,
        };
    }

    private static string DayHour(double time)
    {
        if (time == 0) return "هیچ";

        var result = string.Empty;

        var day = (int)time;
        if (day > 0) result += $" و {day} روز";

        var hour = (int)((time - day) * 24);
        if (hour > 0) result += $" و {hour} ساعت";

        return result[3..];
    }
}
