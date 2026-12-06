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
}
