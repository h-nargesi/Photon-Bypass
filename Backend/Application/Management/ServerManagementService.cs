using Microsoft.Extensions.Options;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Management;
using PhotonBypass.Domain.Management.Model;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.OutSource.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using Serilog;
using System.Text;
using System.Text.RegularExpressions;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Application.Management;

partial class ServerManagementService(
    IRealmRepository realm_repo,
    ITrafficDataRepository traffic_data_repo,
    Lazy<IPlanStateRepository> plan_state_repo,
    Lazy<ISessionRadiusSyncService> session_radius_srv,
    Lazy<IServerRepository> server_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    Lazy<ISocialMediaService> social_srv,
    Lazy<IAccountEntitlementRepository> entitlement_repo,
    Lazy<IJobContext> job_context,
    IOptions<ManagementOptions> options)
    : IServerManagementService
{
    private const int CapacityWindowDays = 30;

    private const double BytesPerMegabitPerSecond = 125_000;

    private const double CapacityWindowSeconds = CapacityWindowDays * 24 * 60 * 60;

    private IRealmRepository RealmRepo { get; } = realm_repo;
    private ITrafficDataRepository TrafficDataRepo { get; } = traffic_data_repo;
    private Lazy<IPlanStateRepository> PlanStateRepo { get; } = plan_state_repo;
    private Lazy<ISessionRadiusSyncService> SessionRadiusSrv { get; } = session_radius_srv;
    private Lazy<IServerRepository> ServerRepo { get; } = server_repo;
    private Lazy<IAccountEntitlementRepository> EntitlementRepo { get; } = entitlement_repo;
    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;
    private Lazy<ISocialMediaService> SocialSrv { get; } = social_srv;
    private Lazy<IJobContext> JobContext { get; } = job_context;
    private IOptions<ManagementOptions> Options { get; } = options;

    public async Task<RealmEntity> GetAvailableRealm()
    {
        var server_capacities = await LoadRealmsCapacityState();

        var realm = server_capacities
            .Where(realm => realm.DemandRate > -1 && realm.IsSelectableForAssignment)
            .OrderBy(s => s.DemandRate)
            .Select(s => s.Realm)
            .FirstOrDefault();

        return realm ?? throw new UserException("ظرفیت سرورها تکمیل است؛ لطفاً بعداً تلاش کنید!",
            "No realm with free capacity is available.");
    }

    public async Task<CertContext> GetDefaultCertificate(int? realm_id)
    {
        var cert_path = Options.Value.DefaultCertPath ??
                        throw new Exception("Default cert-path is not set in config!");

        if (Options.Value.DefaultPrivateKeyOVpn == null)
            throw new Exception("OVpn Private key is not set in config!");

        var friendly_name = realm_id.HasValue
            ? (await RealmRepo.LoadRealms([realm_id.Value])).GetValueOrDefault(realm_id.Value)?.DisplayTitle ?? "All"
            : "All";
        var nas_domain_task = ServerRepo.Value.GetAllActiveNasDomainInRealm(realm_id);

        var cert_file = await File.ReadAllBytesAsync(cert_path);

        var nas_domain_list = await nas_domain_task;

        if (nas_domain_list.Count < 1)
            throw new Exception($"Nas/Domain not found: (realm-id={realm_id})!");

        var ovpn_conf_file = Encoding.UTF8.GetString(cert_file);
        ovpn_conf_file = SetDomain(ovpn_conf_file, friendly_name, nas_domain_list);
        cert_file = Encoding.UTF8.GetBytes(ovpn_conf_file);

        return new CertContext
        {
            Realm = friendly_name,
            PrivateKeyOvpn = Options.Value.DefaultPrivateKeyOVpn,
            CertFile = cert_file,
        };
    }

    public async Task CheckUserServerBalance()
    {
        var realms = await LoadRealmsCapacityState();

        var alarms = new List<string>();

        foreach (var realm_state in realms.Where(r => r.UsageRate > -1))
        {
            var percent = 100 * realm_state.UsageRate;

            switch (percent)
            {
                case < 10:
                    alarms.Add($"Unused Realm: {realm_state.Realm.Name} ({percent:N2}% from {realm_state.EffectiveCapacityBytes})");
                    break;
                case > 90:
                    alarms.Add($"Low Capacity: {realm_state.Realm.Name} ({percent:N2}% from {realm_state.EffectiveCapacityBytes})");
                    break;
            }
        }

        // T4-E: symmetric count alarm — the client gate closes at 100%, so the
        // operator needs the same early warning on the count axis
        foreach (var realm_state in realms.Where(r => r.EffectiveMaxClients.HasValue))
        {
            var percent = 100 * realm_state.ActiveClients / (double)realm_state.EffectiveMaxClients!.Value;

            if (percent >= 90)
            {
                alarms.Add(
                    $"Low Capacity (clients): {realm_state.Realm.Name} ({percent:N2}% from {realm_state.EffectiveMaxClients} client slots)");
            }
        }

        if (alarms.Count != 0)
        {
            // best-effort: a failing operator alert must not kill the
            // capacity job — the next hourly run reports the state again
            try
            {
                await SocialSrv.Value.AlarmServerCapacity(alarms);
            }
            catch (Exception error)
            {
                Log.Error(error, "Server-capacity alarm failed: {0} alarm(s) were not delivered.", alarms.Count);
            }
        }
    }

    public async Task<DataPlaneInfoModel?> GetDataPlaneInfo(int? realm_id)
    {
        var radius_list = await ServerRepo.Value.GetActiveRadiusInRealmOrAll(realm_id);
        var nas_list = await ServerRepo.Value.GetActiveNasInRealmOrAll(realm_id);

        var kind = MergeDataPlaneKind(radius_list);

        // Docs/43 D4: the refresh ability is asked of the data plane through the
        // dispatcher — unlike the flags above, it is never derived from the kind
        if (realm_id.HasValue)
        {
            return new DataPlaneInfoModel
            {
                Kind = kind,
                SupportsOvpnCert = nas_list.Any(IsOvpnCertSource),
                SupportsPasswordChange = radius_list.Count > 0 && kind != DataPlaneKind.Xui,
                SupportsCredentialRotation = kind == DataPlaneKind.Xui,
                SupportsTrafficRefresh = radius_list.Any(SessionRadiusSrv.Value.SupportsTrafficRefresh),
            };
        }

        var all_radius = await ServerRepo.Value.GetAllActiveRadius();

        return new DataPlaneInfoModel
        {
            Kind = kind,
            SupportsOvpnCert = nas_list.Any(IsOvpnCertSource),
            SupportsPasswordChange = all_radius.All(server => GetDataPlaneKind(server) != DataPlaneKind.Xui),
            SupportsCredentialRotation = all_radius.Any(server => GetDataPlaneKind(server) == DataPlaneKind.Xui),
            SupportsTrafficRefresh = all_radius.Any(SessionRadiusSrv.Value.SupportsTrafficRefresh),
        };
    }

    public async Task<ApiResult> SetRealmCapacityOverride(int realm_id, long? override_bytes)
    {
        if (override_bytes is < 0)
        {
            throw new UserException("مقدار ظرفیت واردشده معتبر نیست!",
                $"Capacity override must be null or non-negative: {override_bytes}");
        }

        var realm = (await RealmRepo.GetByIds([realm_id])).TryGetValue(realm_id, out var found) ? found : null;

        if (realm is not { IsActive: true })
        {
            throw new UserException("سرور مورد نظر پیدا نشد!", $"Active realm not found: {realm_id}");
        }

        var old_value = realm.CapacityOverrideBytes;

        var updated = await RealmRepo.SetCapacityOverride(realm_id, override_bytes);

        if (!updated)
        {
            throw new UserException("سرور مورد نظر پیدا نشد!", $"Realm capacity update missed: {realm_id}");
        }

        Log.Information("[user: {0}] Realm capacity override changed: (realm:{1}, {2} -> {3})",
            JobContext.Value.Username, realm_id, old_value, override_bytes);

        return ApiResult.Success("ظرفیت سرور به‌روزرسانی شد.");
    }

    public async Task<List<RealmCapacityModel>> GetRealmsCapacityState()
    {
        var states = await LoadRealmsCapacityState();

        return states.Select(state => new RealmCapacityModel
            {
                RealmId = state.Realm.Id,
                Name = state.Realm.Name,
                Title = state.Realm.DisplayTitle,
                ComputedCapacityBytes = state.ComputedCapacityBytes,
                OverrideBytes = state.OverrideBytes,
                EffectiveCapacityBytes = state.EffectiveCapacityBytes,
                DemandBytes = state.DemandBytes,
                ObservedUsageBytes = state.ObservedUsageBytes,
                Rate = state.DemandRate,
                IsEligibleForAssignment = state.IsEligibleForAssignment,
                ActiveClients = state.ActiveClients,
                EffectiveMaxClients = state.EffectiveMaxClients,
                IsSelectableForAssignment = state.IsSelectableForAssignment,
            })
            .ToList();
    }

    public async Task UpdateTrafficData()
    {
        var last_update_times = await TrafficDataRepo.LastUpdateTime();

        if (last_update_times.Count <= 0) return;

        var locked_realms = (await RealmRepo.TryLockTrafficSync(last_update_times.Keys,
            RenewalBusiness.UpdateTrafficDataTimeSecondLimit)).ToHashSet();

        if (locked_realms.Count <= 0) return;

        var sync_times = last_update_times.Where(pair => locked_realms.Contains(pair.Key))
            .ToDictionary();

        // Load the radius-server list before the parallel section: repositories in
        // this scope share one SqlConnection, so the database reads must all finish
        // before the router fetch and the local traffic fetch start running in
        // parallel. The short-lived cache (ServerRepository) keeps this cheap.
        var radius_list = await ServerRepo.Value.GetAllActiveRadius();

        // SQL datetime cannot hold DateTime.MinValue — on a fresh database with
        // no recorded sync times the lower bound must stay inside the
        // 1753..9999 window or the query overflows
        var sql_min = new DateTime(1753, 1, 1);

        var from = sync_times.Values.Where(time => time.HasValue)
            .Select(time => time!.Value)
            .DefaultIfEmpty(sql_min)
            .Min();

        if (from > sql_min) from = from.AddSeconds(-1);

        var loaded_traffic_task = SessionRadiusSrv.Value.GetTrafficData(radius_list, sync_times);
        var current_traffic_task = TrafficDataRepo.Fetch(from);

        var loaded_traffic = await loaded_traffic_task;
        var current_traffic = await current_traffic_task;

        var traffic_data_list = await Merge(current_traffic, loaded_traffic);

        if (traffic_data_list.Count <= 0) return;

        await TrafficDataRepo.Save(traffic_data_list);
    }

    private async Task<List<RealmCapacityState>> LoadRealmsCapacityState()
    {
        var realms = (await RealmRepo.FetchAllActiveRealm())
            .ToDictionary(k => k.Id);

        var clusters = await ServerRepo.Value.GetAllActiveNasInRealm(realms.Keys);

        // one plan-state read feeds both the demand estimate and the T4
        // client count — the repository call must not be repeated
        var active_plans = await LoadActivePlans();

        var demand_by_realm = LoadRealmDemand(active_plans, realms.Keys);
        var clients_by_realm = CountActiveClientsByRealm(active_plans, realms.Keys);
        var usage_by_nas = await LoadObservedUsage(clusters.SelectMany(cluster => cluster.Value)
            .Select(server => server.Id));

        return clusters.Select(cluster =>
            {
                var realm = realms[cluster.Key];

                return new RealmCapacityState
                {
                    Realm = realm,
                    ComputedCapacityBytes = cluster.Value.Sum(server => server.CapacityBytes),
                    DemandBytes = demand_by_realm.GetValueOrDefault(cluster.Key),
                    ObservedUsageBytes = cluster.Value.Sum(server => usage_by_nas.GetValueOrDefault(server.Id)),
                    ActiveClients = clients_by_realm.GetValueOrDefault(cluster.Key),
                    EffectiveMaxClients = GetEffectiveMaxClients(cluster.Value),
                };
            })
            .ToList();
    }

    private async Task<List<PlanStateEntity>> LoadActivePlans()
    {
        var now = DateTime.Now;

        // Docs/50 phase 5: the timeline decides which accounts hold a usable grant
        // — the materialized entitlement rows (the hourly materializer runs
        // before the capacity check in JobInterval) filter on Current*. The view
        // keeps supplying the axes (the latest renewal's own limits — the
        // current grant's shape for every account without a queue; a queued
        // account demands by its newest purchase's shape).
        var usable = (await EntitlementRepo.Value.GetAll())
            .Where(row => row.CurrentGrantId != null &&
                          (row.EffectiveExpiry == null || row.EffectiveExpiry > now) &&
                          (row.EffectiveTrafficLeft == null || row.EffectiveTrafficLeft > 0))
            .Select(row => row.Id)
            .ToHashSet();

        return (await PlanStateRepo.Value.GetAll())
            .Where(plan => plan.Status == VpnAccountStatus.Active && usable.Contains(plan.Id))
            .ToList();
    }

    private Dictionary<int, double> LoadRealmDemand(List<PlanStateEntity> active_plans, IEnumerable<int> active_realm_ids)
    {
        var realm_mask = active_realm_ids.ToHashSet();

        var demand_by_realm = new Dictionary<int, double>();

        // Docs/22 §2: every account pins one realm — the unrestricted fan-out
        // (bucket-0) is gone with NOT NULL VpnAccount.RealmId
        foreach (var plan in active_plans)
        {
            if (!realm_mask.Contains(plan.RealmId))
            {
                continue;
            }

            demand_by_realm[plan.RealmId] = demand_by_realm.GetValueOrDefault(plan.RealmId) + GetPlanDemand(plan);
        }

        return demand_by_realm;
    }

    /// <summary>
    /// T4-C: one client per active account. <c>PlanState</c> yields exactly one
    /// row per VPN account (the latest renewal) and every account pins exactly
    /// one realm (Docs/22 §2), so the count is a plain per-realm row count.
    /// </summary>
    private static Dictionary<int, int> CountActiveClientsByRealm(List<PlanStateEntity> active_plans,
        IEnumerable<int> active_realm_ids)
    {
        var realm_mask = active_realm_ids.ToHashSet();

        return active_plans
            .Where(plan => realm_mask.Contains(plan.RealmId))
            .GroupBy(plan => plan.RealmId)
            .ToDictionary(grouping => grouping.Key, grouping => grouping.Count());
    }

    /// <summary>
    /// T4-D: every x-ui account is provisioned on all x-ui servers of the
    /// realm (<c>AccountRadiusSyncService.SyncUserAndActive</c>), so the
    /// smallest positive cap binds. Null/0 caps are gate-off; a realm with no
    /// capped x-ui server returns null (gate off).
    /// </summary>
    private static int? GetEffectiveMaxClients(IEnumerable<ServerEntity> nas_cluster)
    {
        var caps = nas_cluster
            .Where(server => (server.Features & ServerFeature.Xui) != 0)
            .Select(server => server.MaxClients)
            .Where(max_clients => max_clients is > 0)
            .ToList();

        return caps.Count > 0 ? caps.Min() : null;
    }

    /// <summary>
    /// T4-D: a plan's demand on the realm over the capacity window is the
    /// smaller of what its quota and its rate ceiling allow. An unlimited
    /// connection count puts no ceiling on the rate, so that bound drops out
    /// (Docs/24 D9) and the quota — or the unmetered default — decides.
    /// </summary>
    private double GetPlanDemand(PlanStateEntity plan)
    {
        double? quota_bound = plan.TrafficLimit.HasValue && plan.TimeLimitInDays.HasValue
            ? plan.TrafficLimit.Value * (CapacityWindowDays / (double)Math.Max((int)plan.TimeLimitInDays.Value, 1))
            : null;

        double? rate_bound = plan.RateLimitInMeg.HasValue && plan.SimultaneousUser.HasValue
            ? (double)plan.RateLimitInMeg.Value * BytesPerMegabitPerSecond * CapacityWindowSeconds *
              Math.Max((int)plan.SimultaneousUser.Value, 1)
            : null;

        return (quota_bound, rate_bound) switch
        {
            ({ } quota, { } rate) => Math.Min(quota, rate),
            ({ } quota, null) => quota,
            (null, { } rate) => rate,
            (null, null) => Options.Value.UnmeteredPlanDemandGigabytes * StaticValues.BytesInGigDouble,
        };
    }

    private async Task<Dictionary<int, double>> LoadObservedUsage(IEnumerable<int> nas_ids)
    {
        var index = DateTime.Now.AddDays(-CapacityWindowDays);

        var traffics = await TrafficDataRepo.Fetch(nas_ids, index);

        return traffics.ToDictionary(
            k => k.Key,
            v => v.Value.Sum(traffic => (double)traffic.TotalData));
    }

    private static string? MergeDataPlaneKind(IEnumerable<ServerEntity> radius_servers)
    {
        var kinds = radius_servers.Select(GetDataPlaneKind).Distinct().ToList();

        return kinds.Count == 1 ? kinds[0] : null;
    }

    private static string? GetDataPlaneKind(ServerEntity server)
    {
        return (server.Features & ServerFeature.Radius) switch
        {
            ServerFeature.UserManager => DataPlaneKind.UserManager,
            ServerFeature.RadiusDesk => DataPlaneKind.RadiusDesk,
            ServerFeature.Xui => DataPlaneKind.Xui,
            _ => null,
        };
    }

    private static bool IsOvpnCertSource(ServerEntity nas)
    {
        return (nas.Features & ServerFeature.Ovpn) != 0 && nas.OsType == OperatingSystem.Mikrotik;
    }

    private static string SetDomain(string cert, string name, IEnumerable<string> domains)
    {
        var remotes = string.Join("\n", domains.Select(domain => $"remote {domain}"));
        cert = SetRemote()
            .Replace(cert, remotes);

        cert = SetTitle()
            .Replace(cert, $"setenv FRIENDLY_NAME \"{SanitizeFriendlyName(name)}\"");

        return cert;
    }

    /// <summary>
    /// The realm title is free text that lands inside a quoted <c>setenv</c> line:
    /// a quote or backslash would end the string early and a control character
    /// would start a new directive (Docs/24 D7).
    /// </summary>
    private static string SanitizeFriendlyName(string name)
    {
        return new string([.. name.Where(character =>
            character != '"' && character != '\\' && !char.IsControl(character))]);
    }

    private async Task<List<TrafficDataEntity>> Merge(List<TrafficDataEntity> destination, List<TrafficDataBinding> source)
    {
        if (source.Count <= 0) return [];

        var destination_dictionary = destination.GroupBy(k => k.NasId)
            .ToDictionary(k => k.Key, v => v.GroupBy(x => x.SessionId)
                .ToDictionary(g => g.Key, g => g.MaxBy(x => x.Id)!));
        var new_data = new List<TrafficDataEntity>();

        var account_dictionary =
            await VpnAccountRepo.Value.GetAccountIdByUsername(source.Select(traffic => traffic.Username).ToHashSet());

        var server_dictionary =
            await ServerRepo.Value.GetServerIdByIpAddress(
                source.Select(traffic => traffic.NasIpAddress)
                    .ToHashSet());

        foreach (var traffic in source)
        {
            if (!server_dictionary.TryGetValue(traffic.NasIpAddress, out var server))
            {
                Log.Error("The incoming traffic data had invalid nas-ip: ({0}).",
                    traffic.NasIpAddress);
                continue;
            }

            if (destination_dictionary.TryGetValue(server.Id, out var data_pack) &&
                data_pack.TryGetValue(traffic.SessionId, out var data))
            {
                if (data.DataIn == traffic.DataIn && data.DataOut == traffic.DataOut &&
                    data.EndSession == traffic.EndSession) continue;

                data.DataOut = traffic.DataOut;
                data.DataIn = traffic.DataIn;
                data.EndSession = traffic.EndSession;
                new_data.Add(data);
            }
            else
            {
                if (!account_dictionary.TryGetValue(traffic.Username, out var account_id))
                {
                    Log.Error("The incoming traffic data had invalid username: ({0}).",
                        traffic.Username);
                    continue;
                }

                new_data.Add(new TrafficDataEntity
                {
                    VpnAccountId = account_id,
                    NasId = server.Id,
                    SessionId = traffic.SessionId,
                    DataIn = traffic.DataIn,
                    DataOut = traffic.DataOut,
                    StartSession = traffic.StartSession,
                    EndSession = traffic.EndSession,
                    Created = traffic.Created,
                });
            }
        }

        return new_data;
    }

    [GeneratedRegex(@"remote server\.domain\.name")]
    private static partial Regex SetRemote();

    [GeneratedRegex(@"setenv FRIENDLY_NAME ""[^""]+""")]
    private static partial Regex SetTitle();

    private sealed record RealmCapacityState
    {
        public required RealmEntity Realm { get; init; }

        public long ComputedCapacityBytes { get; init; }

        public double DemandBytes { get; init; }

        public double ObservedUsageBytes { get; init; }

        public long? OverrideBytes => Realm.CapacityOverrideBytes;

        public long EffectiveCapacityBytes => OverrideBytes ?? ComputedCapacityBytes;

        public bool IsEligibleForAssignment => EffectiveCapacityBytes > 0;

        public double DemandRate => IsEligibleForAssignment ? DemandBytes / EffectiveCapacityBytes : -1;

        public double UsageRate => IsEligibleForAssignment ? ObservedUsageBytes / EffectiveCapacityBytes : -1;

        // T4-C/T4-D: distinct active accounts vs the min x-ui cap of the realm
        public int ActiveClients { get; init; }

        public int? EffectiveMaxClients { get; init; }

        // T4-E: selectable = positive effective capacity AND (no cap OR count below it)
        public bool IsSelectableForAssignment => IsEligibleForAssignment &&
                                                 (EffectiveMaxClients is not int max_clients || ActiveClients < max_clients);
    }
}
