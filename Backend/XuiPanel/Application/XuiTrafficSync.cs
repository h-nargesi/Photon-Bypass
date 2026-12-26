using Microsoft.Extensions.Options;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.ServerBridge;
using PhotonBypass.Xui.WebService;
using Serilog;

namespace PhotonBypass.Xui.Application;

public interface IXuiTrafficSync
{
    Task Run();

    Task<TrafficRefreshOutcome> RefreshAccount(ServerEntity server, VpnAccountEntity account);
}

public class XuiTrafficSync(
    Lazy<IXuiApi> api,
    Lazy<IServerRepository> server_repo,
    Lazy<IVpnAccountRepository> account_repo,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<ITrafficDataRepository> traffic_data_repo,
    Lazy<IRealmRepository> realm_repo,
    Lazy<IDataPlaneBindingRepository> binding_repo,
    Lazy<IGrantHeadReader> head_reader,
    Lazy<IGrantTransitionRunner> transition_runner,
    IOptions<XuiTrafficOptions> options,
    ResourceSynchronization synchronization) : IXuiTrafficSync
{
    private const int HistoryWindowDays = 30;

    /// <summary>
    /// Docs/43 D5: one in-process token per realm around read + compute + write,
    /// shared by the worker (<see cref="Run"/>) and the on-demand sync
    /// (<see cref="RefreshAccount"/>) so the two never write the same anchors at once.
    /// </summary>
    internal const string TrafficSyncTokenPrefix = "xui-traffic-sync:";

    private Lazy<IXuiApi> Api { get; } = api;
    private Lazy<IServerRepository> ServerRepo { get; } = server_repo;
    private Lazy<IVpnAccountRepository> AccountRepo { get; } = account_repo;
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<ITrafficDataRepository> TrafficDataRepo { get; } = traffic_data_repo;
    private Lazy<IRealmRepository> RealmRepo { get; } = realm_repo;
    private Lazy<IDataPlaneBindingRepository> BindingRepo { get; } = binding_repo;
    private Lazy<IGrantHeadReader> HeadReader { get; } = head_reader;
    private Lazy<IGrantTransitionRunner> TransitionRunner { get; } = transition_runner;
    private IOptions<XuiTrafficOptions> Options { get; } = options;
    private ResourceSynchronization Synchronization { get; } = synchronization;

    public async Task Run()
    {
        var server_list = (await ServerRepo.Value.GetAllActiveRadius())
            .Where(server => server.GetSyncKey() == RadiusType.Xui)
            .GroupBy(server => server.RealmId)
            .Select(group => group.First())
            .ToList();

        if (server_list.Count == 0) return;

        // the realm throttle is the worker's cadence guard and stays its own:
        // the on-demand sync never stamps it (Docs/43 D5)
        var locked_realms = (await RealmRepo.Value.TryLockTrafficSync(
            server_list.Select(server => server.RealmId), Options.Value.LockThresholdSeconds)).ToHashSet();

        foreach (var server in server_list.Where(server => locked_realms.Contains(server.RealmId)))
        {
            try
            {
                using var token = await Synchronization.GetToken(TokenKey(server));

                var polled = await Collect(server, DateTime.Now);

                // Docs/50 D7 as amended: the x-ui transition runs right after the poll, under
                // the same realm token — a boundary costs at most one poll interval
                await TransitionRunner.Value.RunForAccounts(polled);
            }
            catch (Exception error)
            {
                Log.Error(error, "XuiTrafficCollector failed: (realm-id={0}, server-id={1}, server={2})",
                    server.RealmId, server.Id, server.Name);
            }
        }
    }

    /// <summary>
    /// Docs/43: the on-demand sync of one account. It never takes the realm
    /// throttle and never lists the server unless the account is stale.
    /// </summary>
    public async Task<TrafficRefreshOutcome> RefreshAccount(ServerEntity server, VpnAccountEntity account)
    {
        if (await IsFresh(account.Id)) return TrafficRefreshOutcome.Fresh;

        ResourceSynchronization.Token token;

        try
        {
            token = await Synchronization.GetToken(TokenKey(server),
                TimeSpan.FromSeconds(Options.Value.RefreshWaitSeconds));
        }
        catch (ResourceSynchronization.WaitExpiredException)
        {
            return TrafficRefreshOutcome.Busy;
        }

        using (token)
        {
            // the wait may have ended right behind the worker's own poll of this realm
            if (await IsFresh(account.Id)) return TrafficRefreshOutcome.Fresh;

            var polled = await Collect(server, DateTime.Now, [account.Id]);

            await TransitionRunner.Value.RunForAccounts(polled);
        }

        return TrafficRefreshOutcome.Refreshed;
    }

    /// <summary>
    /// Docs/43 D6: the last poll time is the freshness signal — no new state. An account
    /// without a renewal has nothing to sync and counts as fresh (it also has no binding).
    /// Docs/50 phase 6: <see cref="DataPlaneAnchor.Of"/> names the poll that governs the
    /// account, so a poll by the previous release during the deploy window still
    /// debounces the dashboard button, and a push reset makes the account stale again.
    /// </summary>
    private async Task<bool> IsFresh(int account_id)
    {
        var renewal = (await HeadReader.Value.GetHeadByAccountIds([account_id])).GetValueOrDefault(account_id);

        if (renewal == null) return true;

        var binding = await BindingRepo.Value.GetByAccount(account_id);

        // the poll time that governs this account — the binding's, or the renewal's
        // transitional column when the previous release polled after the copy
        var polled = DataPlaneAnchor.Of(binding, renewal).LastPoll;

        return polled is { } value &&
               DateTime.Now - value < TimeSpan.FromSeconds(Options.Value.RefreshMinAgeSeconds);
    }

    private static string TokenKey(ServerEntity server)
    {
        return TrafficSyncTokenPrefix + server.RealmId;
    }

    /// <summary>Polls the server and writes the usage; answers the account ids it polled.</summary>
    private async Task<List<int>> Collect(ServerEntity server, DateTime now, IEnumerable<int>? only_accounts = null)
    {
        var only = only_accounts?.ToHashSet();

        var stats_list = await Api.Value.ListClientTraffic(server);

        var known_accounts = await AccountRepo.Value.GetAccountIdByUsername(
            stats_list.Select(stats => stats.Email).ToHashSet());

        // Docs/43: the reconciliation signal belongs to the worker's full pass only
        if (only == null)
        {
            foreach (var unknown in stats_list.Where(stats => !known_accounts.ContainsKey(stats.Email)))
            {
                Log.Warning("XuiTrafficCollector: unknown x-ui client skipped (reconciliation signal): " +
                            "(server={0}, email={1})", server.Name, unknown.Email);
            }
        }
        else
        {
            known_accounts = known_accounts
                .Where(pair => only.Contains(pair.Value))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        if (known_accounts.Count == 0) return [];

        // Docs/50 phase 7: usage is charged to the head grant, never to a queued latest row
        var renewal_dictionary = await HeadReader.Value.GetHeadByAccountIds(known_accounts.Values);

        // Docs/50 phase 6: the counter anchors of the accounts — the binding rows, with the
        // renewal's pre-phase columns as the transitional source during the deploy window
        var binding_dictionary = await BindingRepo.Value.GetByAccountIds(known_accounts.Values);

        var stats_by_account = stats_list
            .Where(stats => known_accounts.TryGetValue(stats.Email, out var account_id) &&
                            renewal_dictionary.ContainsKey(account_id))
            .GroupBy(stats => known_accounts[stats.Email])
            .ToDictionary(group => group.Key, group => group.First());

        if (stats_by_account.Count == 0) return [];

        var today_session_ids = stats_by_account.Keys
            .Select(account_id => XuiTrafficRow.SessionId(account_id, renewal_dictionary[account_id].Id, now))
            .ToList();

        var today_rows = (await TrafficDataRepo.Value.Fetch(server.Id, today_session_ids))
            .ToDictionary(row => row.SessionId);

        var last_nas_ids = await TrafficDataRepo.Value.GetLastNasId(known_accounts.Values, XuiTrafficRow.SessionIdPrefix);

        await RenewalRepo.Value.DbContext.BeginTransactionAsync();

        try
        {
            var rows = new List<TrafficDataEntity>();
            var changed_renewals = new List<RenewalEntity>();
            var changed_bindings = new List<DataPlaneBindingEntity>();

            foreach (var pair in stats_by_account)
            {
                var renewal = renewal_dictionary[pair.Key];
                var binding = binding_dictionary.GetValueOrDefault(pair.Key);

                // the anchor that governs this poll (Docs/50 phase 6): the binding, or —
                // during the deploy window of the D11 copy — the fresher renewal columns
                var (counter_anchor, last_poll) = DataPlaneAnchor.Of(binding, renewal);

                var result = XuiTrafficAccounting.Compute(
                    server.Id, now, pair.Value, renewal,
                    today_rows.GetValueOrDefault(XuiTrafficRow.SessionId(pair.Key, renewal.Id, now)),
                    last_nas_ids.TryGetValue(pair.Key, out var last_nas_id) ? last_nas_id : null,
                    counter_anchor, last_poll,
                    await LoadDailyHistory(pair.Key, last_poll, now));

                if (result.EpochAlarm)
                {
                    Log.Error("XUI-EPOCH-ALARM: the x-ui counter dropped below the anchor " +
                              "(manual reset/restore suspected): (server={0}, account-id={1}, renewal-id={2}, " +
                              "anchor={3}, current={4}, charged={5})",
                        server.Name, pair.Key, renewal.Id, counter_anchor,
                        result.NewSeenCounter, result.Delta);
                }

                if (result.ServerChange)
                {
                    Log.Warning("XuiTrafficCollector: the realm's x-ui server changed; anchor re-based, " +
                                "delta skipped until cleanup: (realm-id={0}, account-id={1})",
                                server.RealmId, pair.Key);
                }

                // the usage truth stays on the renewal; the anchor and the poll
                // time live on the binding (one per account, Docs/50 phase 6)
                renewal.TrafficUsed = result.NewTrafficUsed;

                if (result.NewLastActiveTime is { } last_active)
                {
                    renewal.LastActiveTime = last_active;
                }

                changed_renewals.Add(renewal);

                if (binding == null)
                {
                    binding = new DataPlaneBindingEntity { AccountId = pair.Key };
                    binding_dictionary[pair.Key] = binding;
                }

                binding.ServerId = server.Id;
                binding.CounterAnchor = result.NewSeenCounter;
                binding.LastPollAt = now;
                binding.UpdatedAt = now;
                changed_bindings.Add(binding);

                rows.AddRange(result.Rows);
            }

            await TrafficDataRepo.Value.Save(rows);
            await RenewalRepo.Value.Save(changed_renewals);
            await BindingRepo.Value.Save(changed_bindings);

            await RenewalRepo.Value.DbContext.CommitAsync();

            // Docs/46 D4: only an over-count is alarming. A lower sum can be
            // the migrated usage baseline when no legacy row is retained.
            if (only == null)
            {
                var traffic_sums = await TrafficDataRepo.Value.GetTrafficSums(stats_by_account.Keys);

                foreach (var (account_id, divergent_renewal, traffic_data_sum)
                         in FindTrafficDivergences(renewal_dictionary, traffic_sums))
                {
                    Log.Error("XUI-TRAFFIC-DIVERGENCE: TrafficData exceeds the renewal's " +
                              "TrafficUsed column (Docs/46 D4): (server={0}, account-id={1}, renewal-id={2}, " +
                              "traffic-used={3}, traffic-data-sum={4})",
                        server.Name, account_id, divergent_renewal.Id, divergent_renewal.TrafficUsed, traffic_data_sum);
                }
            }
        }
        catch
        {
            try
            {
                await RenewalRepo.Value.DbContext.RollbackAsync();
            }
            catch (Exception rollback_error)
            {
                Log.Error(rollback_error, "XuiTrafficCollector rollback failed: (server={0})", server.Name);
            }

            throw;
        }

        return [.. stats_by_account.Keys];
    }

    private async Task<IReadOnlyDictionary<DateTime, long>?> LoadDailyHistory(
        int account_id, DateTime? last_poll, DateTime now)
    {
        if (last_poll is not { } poll || poll.Date >= now.Date)
        {
            return null;
        }

        var history = await TrafficDataRepo.Value.Fetch(account_id, now.AddDays(-HistoryWindowDays));

        return history
            .GroupBy(row => row.StartSession.Date)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.TotalData));
    }

    /// <summary>
    /// Docs/46 D4: reports over-counts only. A lower TrafficData sum is expected
    /// for migrated accounts when their seeded baseline has no legacy row.
    /// </summary>
    internal static List<(int AccountId, RenewalEntity Renewal, long TrafficDataSum)> FindTrafficDivergences(
        Dictionary<int, RenewalEntity> renewal_dictionary, Dictionary<int, long> traffic_sums)
    {
        var divergences = new List<(int AccountId, RenewalEntity Renewal, long TrafficDataSum)>();

        foreach (var sum in traffic_sums)
        {
            if (renewal_dictionary.GetValueOrDefault(sum.Key) is not { } renewal) continue;
            if (sum.Value <= renewal.TrafficUsed) continue;

            divergences.Add((sum.Key, renewal, sum.Value));
        }

        return divergences;
    }
}
