using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using Serilog;

namespace PhotonBypass.Application.Plan;

class PlanUsageReader(
    Lazy<IPlanStateRepository> plan_state_repo,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IServerRepository> server_repo) : IPlanUsageReader
{
    private Lazy<IPlanStateRepository> PlanStateRepo { get; } = plan_state_repo;
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IServerRepository> ServerRepo { get; } = server_repo;

    public async Task<PlanUsageSnapshot?> GetUsage(int account_id)
    {
        var plan = await PlanStateRepo.Value.GetPlanState(account_id);

        if (plan == null) return null;

        return await GetUsage(plan);
    }

    public async Task<PlanUsageSnapshot> GetUsage(PlanStateEntity plan)
    {
        var renewal = await LoadXuiRenewal(plan);

        return BuildSnapshot(plan, renewal);
    }

    public async Task<Dictionary<int, PlanUsageSnapshot>> GetUsage(IEnumerable<int> account_ids)
    {
        var id_list = account_ids.Distinct().ToList();
        var account_id_set = id_list.ToHashSet();

        var plan_dictionary = (await PlanStateRepo.Value.GetAll())
            .Where(plan => account_id_set.Contains(plan.Id))
            .ToDictionary(plan => plan.Id);

        if (plan_dictionary.Count == 0) return [];

        var realm_servers = (await ServerRepo.Value.GetAllActiveRadius())
            .GroupBy(server => server.RealmId)
            .ToDictionary(group => group.Key, group => group.First());

        var renewal_dictionary = await RenewalRepo.Value.GetLatestByAccountIds(
            plan_dictionary.Values
                .Where(plan => IsXuiRealm(plan.RealmId, realm_servers))
                .Select(plan => plan.Id));

        return plan_dictionary.Values.ToDictionary(
            plan => plan.Id,
            plan => BuildSnapshot(plan, renewal_dictionary.GetValueOrDefault(plan.Id)));
    }

    private async Task<RenewalEntity?> LoadXuiRenewal(PlanStateEntity plan)
    {
        var realm_servers = await ServerRepo.Value.GetActiveRadiusInRealmOrAll(plan.RealmId);

        if (!realm_servers.Any(server => (server.Features & ServerFeature.Xui) != 0))
        {
            return null;
        }

        var renewal_dictionary = await RenewalRepo.Value.GetLatestByAccountIds([plan.Id]);

        return renewal_dictionary.GetValueOrDefault(plan.Id);
    }

    private static bool IsXuiRealm(int realm_id, Dictionary<int, ServerEntity> realm_servers)
    {
        return realm_servers.GetValueOrDefault(realm_id) is { } server &&
               (server.Features & ServerFeature.Xui) != 0;
    }

    private static PlanUsageSnapshot BuildSnapshot(PlanStateEntity plan, RenewalEntity? renewal)
    {
        if (renewal == null)
        {
            return FromView(plan);
        }

        // Migrated renewals may carry authoritative usage before the first
        // collector poll. LastSeenCounter also identifies seeded unlimited plans.
        var has_renewal_traffic = renewal.LastPollTime.HasValue ||
                                  renewal.LastSeenCounter.HasValue ||
                                  renewal.CumulativeTrafficLeft.HasValue;
        var has_renewal_expiry = renewal.LastPollTime.HasValue || HasStackedExpiry(renewal);

        if (!has_renewal_traffic && !has_renewal_expiry)
        {
            Log.Debug("PlanUsageReader: x-ui renewal has never been polled; falling back to the view: " +
                      "(account-id={0}, renewal-id={1})", plan.Id, renewal.Id);
        }

        return new PlanUsageSnapshot
        {
            AccountId = plan.Id,
            TrafficUsed = has_renewal_traffic ? renewal.TrafficUsed : plan.TrafficUsed,
            // A pre-D16 finite renewal still falls back to the view.
            TrafficLeft = has_renewal_traffic && HasStackedTrafficLeft(renewal)
                ? renewal.CumulativeTrafficLeft - renewal.TrafficUsed
                : plan.TrafficLeft,
            LastActiveTime = renewal.LastActiveTime ?? plan.LastConnectTime,
            ExpirationDate = has_renewal_expiry && HasStackedExpiry(renewal)
                ? renewal.ExpirationDate
                : plan.ExpirationDate,
        };
    }

    private static bool HasStackedTrafficLeft(RenewalEntity renewal)
    {
        return renewal.CumulativeTrafficLeft.HasValue || renewal.TrafficLimit is null;
    }

    private static bool HasStackedExpiry(RenewalEntity renewal)
    {
        return renewal.ExpirationDate.HasValue || renewal.TimeLimitInDays is null;
    }

    private static PlanUsageSnapshot FromView(PlanStateEntity plan)
    {
        return new PlanUsageSnapshot
        {
            AccountId = plan.Id,
            TrafficUsed = plan.TrafficUsed,
            TrafficLeft = plan.TrafficLeft,
            LastActiveTime = plan.LastConnectTime,
            ExpirationDate = plan.ExpirationDate,
        };
    }
}
