using PhotonBypass.Application.Account;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using Serilog;

namespace PhotonBypass.Application.Management;

public interface IWalletThresholdService
{
    public const string HistoryTitle = "آستانه کیف پول";

    Task CheckAndApply();

    Task Evaluate(int user_id);
}

class WalletThresholdService(
    IGroupThreshold group_threshold,
    IWalletRepository wallet_repo,
    Lazy<IPanelUserRepository> panel_user_repo, Lazy<IVpnAccountRepository> vpn_account_repo,
    Lazy<IHistoryRepository> history_repo,
    Lazy<IAccountRadiusSyncService> account_radius_srv,
    Lazy<IJobContext> job_context,
    TimeProvider time_provider) : IWalletThresholdService
{
    private const string DeactivatedValue = "deactivated";
    private const string ActivatedValue = "activated";

    private const int MaxAttempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private IGroupThreshold GroupThreshold { get; } = group_threshold;
    private IWalletRepository WalletRepo { get; } = wallet_repo;
    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;
    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;
    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;
    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;
    private Lazy<IJobContext> JobContext { get; } = job_context;
    private TimeProvider TimeProvider { get; } = time_provider;

    public async Task CheckAndApply()
    {
        // The sweep covers every grouped user — the group threshold is
        // mandatory since Docs/56 D4, so no "null threshold = sweep off"
        // filter exists anymore (Docs/28 D4 as amended).
        var sweep = await WalletRepo.GetUserGroupSweep();

        if (sweep.Count == 0)
        {
            return;
        }

        var ruled = sweep.Select(row => row.UserId).ToHashSet();
        var below = sweep.Where(row => row.Below).Select(row => row.UserId).ToHashSet();
        var last_states = await HistoryRepo.Value.GetLastByTitle(IWalletThresholdService.HistoryTitle);

        var to_deactivate = below
            .Where(id => last_states.GetValueOrDefault(id)?.Value != DeactivatedValue)
            .ToList();

        var to_activate = last_states
            .Where(p => ruled.Contains(p.Key) && p.Value.Value == DeactivatedValue && !below.Contains(p.Key))
            .Select(p => p.Key)
            .ToList();

        if (to_deactivate.Count == 0 && to_activate.Count == 0)
        {
            return;
        }

        // Docs/22 D8: the wallet belongs to the panel user, so the rule sweeps
        // every Active VPN account of the user (Docs/20 D13 semantics per
        // account); the state history is one row per user per transition —
        // GetLastByTitle groups by Target, so per-account rows would oscillate
        // for a multi-account user
        var active_usernames = (await VpnAccountRepo.Value.GetVisibleByUsers(to_deactivate.Concat(to_activate)))
            .Where(account => account.Status == VpnAccountStatus.Active)
            .ToLookup(account => account.UserId, account => account.Username);

        foreach (var user_id in to_deactivate)
        {
            await ApplyUser(user_id, active_usernames[user_id].ToList(), deactivate: true,
                last_states.GetValueOrDefault(user_id));
        }

        foreach (var user_id in to_activate)
        {
            await ApplyUser(user_id, active_usernames[user_id].ToList(), deactivate: false,
                last_states.GetValueOrDefault(user_id));
        }
    }

    public async Task Evaluate(int user_id)
    {
        // Event-driven evaluation is for active users only (Docs/28 D4): a
        // credit must not switch the configs of a panel-deactivated user back
        // on — set-status does that when the panel user is reactivated.
        if (await PanelUserRepo.Value.GetActiveUser(user_id) == null)
        {
            return;
        }

        // NULL answers "the user belongs to no group" (the groupless admin)
        // since the threshold became mandatory (Docs/56 D4) — such a user is
        // outside the sweep.
        var threshold = await GroupThreshold.ThresholdOf(user_id);

        if (threshold == null)
        {
            return;
        }

        var below = await WalletRepo.GetBalance(user_id) < threshold.Value;
        var last = await HistoryRepo.Value.GetLastByTitle(user_id, IWalletThresholdService.HistoryTitle);

        if (!below && last?.Value != DeactivatedValue)
        {
            return;
        }

        var usernames = (await VpnAccountRepo.Value.GetVisibleByUsers([user_id]))
            .Where(account => account.Status == VpnAccountStatus.Active)
            .Select(account => account.Username)
            .ToList();

        await ApplyUser(user_id, usernames, deactivate: below, last);
    }

    private async Task ApplyUser(int user_id, List<string> usernames, bool deactivate, HistoryEntity? last)
    {
        if (usernames.Count == 0)
        {
            return;
        }

        var targets = string.Join(",", usernames);

        if (deactivate)
        {
            Log.Warning("[wallet-threshold] Deactivating radius users: (user-id:{0}, targets:{1})", user_id, targets);
        }
        else
        {
            Log.Information("[wallet-threshold] Activating radius users: (user-id:{0}, targets:{1})", user_id, targets);
        }

        if (!await RadiusBestEffort(user_id, usernames, deactivate, targets))
        {
            return;
        }

        var unchanged = deactivate ? last?.Value == DeactivatedValue : last?.Value != DeactivatedValue;

        if (unchanged)
        {
            return;
        }

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = user_id,
            Category = EventCategory.Transaction,
            Type = EventType.Information,
            Title = IWalletThresholdService.HistoryTitle,
            Value = deactivate ? DeactivatedValue : ActivatedValue,
            Description = deactivate
                ? "موجودی زیر آستانه؛ کانفیگ‌ها غیرفعال شد."
                : "موجودی بالای آستانه؛ کانفیگ‌ها فعال شد.",
        });
    }

    private async Task<bool> RadiusBestEffort(int user_id, List<string> usernames, bool deactivate, string targets)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (deactivate)
                {
                    await AccountRadiusSrv.Value.DeactivateUsers(usernames);
                }
                else
                {
                    await AccountRadiusSrv.Value.ActivateUsers(usernames);
                }

                return true;
            }
            catch (Exception error)
            {
                if (attempt >= MaxAttempts)
                {
                    Log.Error(error, "[wallet-threshold] Radius sync failed after {Attempts} attempts; the hourly run retries: user-id={UserId}, deactivate={Deactivate}, targets={Targets}",
                        attempt, user_id, deactivate, targets);

                    return false;
                }

                Log.Warning(error, "[wallet-threshold] Radius sync failed, retrying: user-id={UserId}, deactivate={Deactivate}, attempt={Attempt}/{MaxAttempts}",
                    user_id, deactivate, attempt, MaxAttempts);
            }

            await Task.Delay(RetryDelay, TimeProvider);
        }
    }
}
