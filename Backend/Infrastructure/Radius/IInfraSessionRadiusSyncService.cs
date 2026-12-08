using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;

namespace PhotonBypass.Infra.Radius;

public interface IInfraSessionRadiusSyncService
{
    Task<List<UserConnectionBinding>> GetActiveConnections(ServerEntity radius, string username);

    Task CloseConnectionBySessionId(ServerEntity radius, ServerEntity nas, string session_id);

    Task CloseConnectionByUsername(ServerEntity radius, string username);

    Task<List<TrafficDataBinding>> GetTrafficData(ServerEntity radius, DateTime? index);

    /// <summary>
    /// Reads the <c>user-profile.end-time</c> of the pending first-auth renewals
    /// (Docs/39 D7): one exact profile row per query — by user and profile name,
    /// never a date filter. User Manager answers; the other data planes have no
    /// first-auth semantics and return an empty list.
    /// </summary>
    Task<List<FirstAuthEndTimesBinding>> GetFirstAuthEndTimes(ServerEntity radius, IEnumerable<FirstAuthQuery> queries);

    /// <summary>
    /// The abilities this data plane offers to the layers above (Docs/43 D4) —
    /// read without any I/O; a plane without an ability reports <see cref="DataPlaneAbility.None"/>.
    /// </summary>
    DataPlaneAbility Abilities { get; }

    /// <summary>
    /// The on-demand usage sync of one account (Docs/43). Only a plane that
    /// reports <see cref="DataPlaneAbility.AccountTrafficRefresh"/> implements it;
    /// every other plane answers <see cref="TrafficRefreshOutcome.Unsupported"/>.
    /// </summary>
    Task<TrafficRefreshOutcome> RefreshAccountTraffic(ServerEntity radius, VpnAccountEntity account);
}