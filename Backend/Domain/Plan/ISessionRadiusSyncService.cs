using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;

namespace PhotonBypass.Domain.Plan;

public interface ISessionRadiusSyncService
{
    Task<List<UserConnectionBinding>> GetActiveConnections(int? realm_id, string username);

    Task CloseConnectionBySessionId(ServerEntity nas, string session_id);

    Task CloseConnectionByUsername(int? realm_id, string username);

    Task<List<TrafficDataBinding>> GetTrafficData(Dictionary<int, DateTime?> indexes);

    Task<List<TrafficDataBinding>> GetTrafficData(IReadOnlyCollection<ServerEntity> radius_list,
        Dictionary<int, DateTime?> indexes);

    /// <summary>
    /// Reads the router's <c>user-profile.end-time</c> for the pending
    /// first-auth renewals of one realm (Docs/39 D7) — the activation
    /// read-back the hourly job corrects the renewals from.
    /// </summary>
    Task<List<FirstAuthEndTimesBinding>> GetFirstAuthEndTimes(int realm_id, IEnumerable<FirstAuthQuery> queries);

    /// <summary>
    /// Whether this server's data plane can sync the usage of a single account
    /// on demand (Docs/43 D4) — asked of the data plane, never derived from its kind.
    /// </summary>
    bool SupportsTrafficRefresh(ServerEntity server);

    /// <summary>
    /// Syncs the usage of one account from its realm's data plane on demand
    /// (Docs/43): the first server of the realm that has the ability answers;
    /// a realm without it answers <see cref="TrafficRefreshOutcome.Unsupported"/>.
    /// </summary>
    Task<TrafficRefreshOutcome> RefreshAccountTraffic(VpnAccountEntity account);
}
