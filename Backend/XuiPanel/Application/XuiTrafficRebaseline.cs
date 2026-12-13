using System.Numerics;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.ServerBridge;
using PhotonBypass.Xui.WebService;
using Serilog;

namespace PhotonBypass.Xui.Application;

/// <summary>
/// Docs/46 D2: the x-ui implementation of the migration-cohort traffic
/// re-baseline. Per account it reads the latest renewal's decision columns,
/// the non-legacy TrafficData sum and the quota the
/// x-ui client enforces today, computes the deficit and writes it as ONE
/// synthetic legacy row (Docs/17 D8: no fabricated daily history) dated one
/// day before the renewal's purchase, so the view's band math, the renewal
/// columns and the enforcement agree again. Each account is written inside
/// its own transaction behind the realm's traffic token.
/// </summary>
public class XuiTrafficRebaseline(
    Lazy<IXuiApi> api,
    Lazy<IServerRepository> server_repo,
    Lazy<IPlanStateRepository> plan_state_repo,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<ITrafficDataRepository> traffic_data_repo,
    ResourceSynchronization synchronization) : IXuiTrafficRebaseline
{
    /// <summary>The legacy row's session marker: <c>xui:{account}:{renewal}:legacy</c>.</summary>
    public const string LegacyMarker = "legacy";

    private Lazy<IXuiApi> Api { get; } = api;
    private Lazy<IServerRepository> ServerRepo { get; } = server_repo;
    private Lazy<IPlanStateRepository> PlanStateRepo { get; } = plan_state_repo;
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<ITrafficDataRepository> TrafficDataRepo { get; } = traffic_data_repo;
    private ResourceSynchronization Synchronization { get; } = synchronization;

    public async Task<List<XuiTrafficRebaselineRow>> Run(bool dry_run, bool align)
    {
        var server_list = (await ServerRepo.Value.GetAllActiveRadius())
            .Where(server => server.GetSyncKey() == RadiusType.Xui)
            .GroupBy(server => server.RealmId)
            .Select(group => group.First())
            .ToList();

        var report = new List<XuiTrafficRebaselineRow>();

        foreach (var server in server_list)
        {
            try
            {
                // Docs/43 D5: the realm token the worker and the on-demand sync
                // share — the reads and writes below never overlap with a poll
                using var token = await Synchronization.GetToken(TokenKey(server));

                report.AddRange(await RunPerRealm(server, dry_run, align));
            }
            catch (Exception error)
            {
                Log.Error(error, "XuiTrafficRebaseline failed: (realm-id={0}, server-id={1}, server={2})",
                    server.RealmId, server.Id, server.Name);
                throw;
            }
        }

        return report;
    }

    private async Task<List<XuiTrafficRebaselineRow>> RunPerRealm(ServerEntity server, bool dry_run, bool align)
    {
        var plans = (await PlanStateRepo.Value.GetAll())
            .Where(plan => plan.RealmId == server.RealmId)
            .ToList();

        var renewals = await RenewalRepo.Value.GetByAccountIds(plans.Select(plan => plan.Id));

        if (renewals.Count == 0) return [];

        var renewals_by_account = renewals
            .GroupBy(renewal => renewal.VpnAccountId)
            .ToDictionary(group => group.Key, group => group.ToList());

        var latest_by_account = renewals_by_account.ToDictionary(
            pair => pair.Key, pair => pair.Value[^1]);

        // one remote read per realm: the quotas the clients enforce today (the
        // align target) and the up/down ratios of the legacy lumps' split
        var clients = (await Api.Value.ListClients(server))
            .GroupBy(client => client.Email, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First());

        var stats = (await Api.Value.ListClientTraffic(server))
            .GroupBy(stat => stat.Email, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First());

        // Exclude existing legacy rows when calculating a missing baseline.
        // The collector's reconciliation alarm separately sums all rows.
        var traffic_sums = await TrafficDataRepo.Value.GetTrafficSums(latest_by_account.Keys, LegacyMarker);

        var legacy_session_ids = latest_by_account
            .Select(pair => LegacySessionId(pair.Key, pair.Value.Id))
            .ToList();

        var existing_legacy = (await TrafficDataRepo.Value.Fetch(server.Id, legacy_session_ids))
            .Select(row => row.VpnAccountId)
            .ToHashSet();

        var report = new List<XuiTrafficRebaselineRow>();

        foreach (var (account_id, renewal) in latest_by_account)
        {
            var plan = plans.First(row => row.Id == account_id);

            var row = await RebaselineAccount(
                server, account_id, plan.Username, renewal, renewals_by_account[account_id],
                clients.GetValueOrDefault(plan.Username), stats.GetValueOrDefault(plan.Username),
                traffic_sums.GetValueOrDefault(account_id), existing_legacy.Contains(account_id),
                dry_run, align);

            report.Add(row);

            Log.Information("XuiTrafficRebaseline: (server={0}, account-id={1}, user={2}, action={3}, deficit={4}, " +
                            "traffic-used={5}, traffic-data-sum={6}, xui-quota={7}, cum-left {8} → {9})",
                server.Name, account_id, plan.Username, row.Action, row.DeficitBytes, row.TrafficUsedBytes,
                row.TrafficDataSumBytes, row.XuiQuotaBytes, row.OldCumulativeTrafficLeft, row.NewCumulativeTrafficLeft);
        }

        return report;
    }

    private async Task<XuiTrafficRebaselineRow> RebaselineAccount(
        ServerEntity server, int account_id, string username, RenewalEntity renewal,
        List<RenewalEntity> account_renewals, XuiClientModel? client, XuiClientTrafficModel? stats,
        long traffic_data_sum, bool has_legacy_row, bool dry_run, bool align)
    {
        var row = BuildRow(server.RealmId, account_id, username, renewal, client, traffic_data_sum);

        // an unlimited band (any renewal of the account without a limit) has
        // NULL view traffic columns — there is nothing to rebase
        if (renewal.TrafficLimit == null || account_renewals.Any(item => item.TrafficLimit == null))
        {
            return row with { Action = "skipped:unlimited-traffic-band" };
        }

        if (client == null)
        {
            return row with { Action = "skipped:no-x-ui-client" };
        }

        var xui_quota = client.TotalTrafficBytes;

        // aligning an unlimited side onto a limited one (either direction)
        // re-grants or revokes quota — a divergence a human must look at
        if (align && (renewal.CumulativeTrafficLeft == null) != (xui_quota == 0))
        {
            return row with { Action = "skipped:quota-shape-mismatch" };
        }

        // the band end the view's TrafficLeft is measured against
        var range_end = account_renewals.Sum(item => item.TrafficLimit)!.Value;

        var align_quota = align && renewal.CumulativeTrafficLeft != xui_quota;

        // Docs/46 D2/D3: with align the target is the quota x-ui enforces —
        // the legacy row closes the gap between the band end and that target;
        // without it the panel's own columns stay and the row only makes the
        // seeded TrafficUsed visible to the TrafficData sum. The TrafficUsed −
        // sum term absorbs any growth the last poll has not booked yet.
        var deficit = align
            ? range_end - xui_quota + renewal.TrafficUsed - traffic_data_sum
            : renewal.TrafficUsed - traffic_data_sum;

        if (align && deficit < 0)
        {
            return row with { Action = "skipped:negative-deficit", DeficitBytes = deficit };
        }

        var insert_legacy = !has_legacy_row && deficit > 0;

        if (!insert_legacy && !align_quota)
        {
            return row with
            {
                Action = has_legacy_row ? "skipped:already-rebaselined" : "skipped:no-deficit",
                DeficitBytes = deficit,
            };
        }

        var action = (insert_legacy, align_quota) switch
        {
            (true, true) => "aligned+legacy-inserted",
            (true, false) => "legacy-inserted",
            _ => "aligned",
        };

        if (dry_run)
        {
            return row with { Action = "dry-run:" + action, DeficitBytes = deficit };
        }

        await RenewalRepo.Value.DbContext.BeginTransactionAsync();

        try
        {
            if (insert_legacy)
            {
                var legacy_day = renewal.Created.Date.AddDays(-1);

                var (data_in, data_out) = SplitByDirection(deficit, stats);

                await TrafficDataRepo.Value.Save(
                [
                    new TrafficDataEntity
                    {
                        VpnAccountId = account_id,
                        NasId = server.Id,
                        SessionId = LegacySessionId(account_id, renewal.Id),
                        // one day before the renewal's purchase: the chart shows
                        // the pre-panel past as a single legacy lump (Docs/17 D8)
                        StartSession = legacy_day,
                        EndSession = legacy_day.AddDays(1),
                        DataIn = data_in,
                        DataOut = data_out,
                    },
                ]);
            }

            if (align_quota)
            {
                renewal.CumulativeTrafficLeft = xui_quota;

                await RenewalRepo.Value.Save(renewal);
            }

            await RenewalRepo.Value.DbContext.CommitAsync();
        }
        catch
        {
            try
            {
                await RenewalRepo.Value.DbContext.RollbackAsync();
            }
            catch (Exception rollback_error)
            {
                Log.Error(rollback_error, "XuiTrafficRebaseline rollback failed: (server={0}, account-id={1})",
                    server.Name, account_id);
            }

            throw;
        }

        return row with
        {
            Action = action,
            DeficitBytes = insert_legacy ? deficit : 0,
            NewCumulativeTrafficLeft = renewal.CumulativeTrafficLeft,
        };
    }

    private static XuiTrafficRebaselineRow BuildRow(
        int realm_id, int account_id, string username, RenewalEntity renewal,
        XuiClientModel? client, long traffic_data_sum)
    {
        return new XuiTrafficRebaselineRow
        {
            AccountId = account_id,
            Username = username,
            RealmId = realm_id,
            Action = "",
            TrafficUsedBytes = renewal.TrafficUsed,
            TrafficDataSumBytes = traffic_data_sum,
            XuiQuotaBytes = client?.TotalTrafficBytes ?? 0,
            OldCumulativeTrafficLeft = renewal.CumulativeTrafficLeft,
            NewCumulativeTrafficLeft = renewal.CumulativeTrafficLeft,
        };
    }

    /// <summary>
    /// Docs/17 D11: the sum is exact, the daily split approximate — the legacy
    /// lump splits by the client's live up/down ratio, all-in when unknown.
    /// </summary>
    private static (long DataIn, long DataOut) SplitByDirection(long total, XuiClientTrafficModel? stats)
    {
        var ratio_total = stats?.Total ?? 0;

        if (ratio_total <= 0) return (total, 0);

        var data_out = (long)((BigInteger)total * stats!.Up / ratio_total);

        return (total - data_out, data_out);
    }

    private static string LegacySessionId(int account_id, int renewal_id)
    {
        return $"{XuiTrafficRow.SessionIdPrefix}{account_id}:{renewal_id}:{LegacyMarker}";
    }

    private static string TokenKey(ServerEntity server)
    {
        return XuiTrafficSync.TrafficSyncTokenPrefix + server.RealmId;
    }
}
