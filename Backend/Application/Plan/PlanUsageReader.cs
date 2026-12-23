using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using Serilog;

namespace PhotonBypass.Application.Plan;

class PlanUsageReader(
    Lazy<IPlanStateRepository> plan_state_repo,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IServerRepository> server_repo,
    Lazy<IDataPlaneBindingRepository> binding_repo) : IPlanUsageReader
{
    private Lazy<IPlanStateRepository> PlanStateRepo { get; } = plan_state_repo;
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IServerRepository> ServerRepo { get; } = server_repo;
    private Lazy<IDataPlaneBindingRepository> BindingRepo { get; } = binding_repo;

    public async Task<PlanUsageSnapshot?> GetUsage(int account_id)
    {
        var plan = await PlanStateRepo.Value.GetPlanState(account_id);

        if (plan == null) return null;

        return await GetUsage(plan);
    }

    public async Task<PlanUsageSnapshot> GetUsage(PlanStateEntity plan)
    {
        var renewal = await LoadXuiRenewal(plan);
        var binding = renewal == null ? null : await BindingRepo.Value.GetByAccount(plan.Id);

        return BuildSnapshot(plan, renewal, binding);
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

        var xui_accounts = plan_dictionary.Values
            .Where(plan => IsXuiRealm(plan.RealmId, realm_servers))
            .Select(plan => plan.Id)
            .ToList();

        var renewal_dictionary = await RenewalRepo.Value.GetLatestByAccountIds(xui_accounts);

        // Docs/50 phase 6: the binding rows tell whether the account's x-ui side
        // was ever polled, pushed or seeded — the "authoritative renewal
        // columns" signal, previously the renewal's anchor columns
        var binding_dictionary = await BindingRepo.Value.GetByAccountIds(xui_accounts);

        return plan_dictionary.Values.ToDictionary(
            plan => plan.Id,
            plan => BuildSnapshot(plan, renewal_dictionary.GetValueOrDefault(plan.Id),
                binding_dictionary.GetValueOrDefault(plan.Id)));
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

    private static PlanUsageSnapshot BuildSnapshot(
        PlanStateEntity plan, RenewalEntity? renewal, DataPlaneBindingEntity? binding = null)
    {
        if (renewal == null)
        {
            return FromView(plan);
        }

        // Migrated renewals may carry authoritative usage before the first collector poll,
        // and a seeded anchor identifies seeded unlimited plans. Docs/50 phase 6: the anchor
        // lives on the binding, and DataPlaneAnchor.Of is the one rule that may consult the
        // renewal's legacy columns (the deploy window of the D11 copy).
        var anchor = DataPlaneAnchor.Of(binding, renewal);
        var has_anchor = anchor.CounterAnchor.HasValue || anchor.LastPoll.HasValue;
        var has_renewal_traffic = has_anchor || renewal.CumulativeTrafficLeft.HasValue;
        var has_renewal_expiry = has_anchor || HasStackedExpiry(renewal);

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
