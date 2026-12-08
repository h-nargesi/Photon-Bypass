using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.RadiusDesk.WebService;
using PhotonBypass.Infra.Radius;

namespace PhotonBypass.RadiusDesk.Application;

public class SessionRadiusSyncRadiusDeskService(RadWebApiOptionContext web_web_api_context) : IInfraSessionRadiusSyncService
{
    public Task<List<UserConnectionBinding>> GetActiveConnections(ServerEntity radius, string username)
    {
        web_web_api_context.WebApiConfig = radius.Config?.WebApiConfig ??
                                           throw new Exception($"The web-config is not set for server ({radius.Id}:{radius.Name})");

        throw new NotImplementedException();
    }

    public Task CloseConnectionBySessionId(ServerEntity radius, ServerEntity nas, string session_id)
    {
        throw new NotImplementedException();
    }

    public Task CloseConnectionByUsername(ServerEntity radius, string username)
    {
        throw new NotImplementedException();
    }

    public Task<List<TrafficDataBinding>> GetTrafficData(ServerEntity radius, DateTime? index)
    {
        throw new NotImplementedException();
    }

    public Task<List<FirstAuthEndTimesBinding>> GetFirstAuthEndTimes(ServerEntity radius, IEnumerable<FirstAuthQuery> queries)
    {
        throw new NotImplementedException();
    }

    /// <summary>Docs/43 D3: RadiusDesk has no on-demand usage sync; the periodic one is its only source.</summary>
    public DataPlaneAbility Abilities => DataPlaneAbility.None;

    public Task<TrafficRefreshOutcome> RefreshAccountTraffic(ServerEntity radius, VpnAccountEntity account)
    {
        return Task.FromResult(TrafficRefreshOutcome.Unsupported);
    }
}