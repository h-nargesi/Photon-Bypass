using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Xui.WebService;
using Serilog;

namespace PhotonBypass.Xui.Application;

public class SessionRadiusSyncXuiService(Lazy<IXuiApi> api, Lazy<IXuiTrafficSync> traffic_sync) : IInfraSessionRadiusSyncService
{
    private Lazy<IXuiApi> Api { get; } = api;
    private Lazy<IXuiTrafficSync> TrafficSync { get; } = traffic_sync;

    /// <summary>
    /// Docs/43 D4: the ability is declared here, beside its implementation — the
    /// dispatcher asks the data plane and the layers above never name a kind.
    /// </summary>
    public DataPlaneAbility Abilities => DataPlaneAbility.AccountTrafficRefresh;

    /// <summary>Docs/43: the on-demand usage sync of one account (the worker's own core).</summary>
    public Task<TrafficRefreshOutcome> RefreshAccountTraffic(ServerEntity radius, VpnAccountEntity account)
    {
        return TrafficSync.Value.RefreshAccount(radius, account);
    }

    public async Task<List<UserConnectionBinding>> GetActiveConnections(ServerEntity radius, string username)
    {
        var online = await Api.Value.ListOnlineClients(radius);

        var client = online.FirstOrDefault(entry => entry.Email == username);

        if (client == null) return [];

        return client.Ips.Keys
            .Select(ip => new UserConnectionBinding
            {
                SessionId = $"xui:{ip}",
                NasIpAddress = radius.IpAddress,
                Username = username,
                CallerId = ip,
                UpTime = TimeSpan.Zero,
                State = ConnectionState.Up,
            })
            .ToList();
    }

    // A real disconnect is a client disable (updateClient with enable=false ⇒
    // RemoveUser upstream, plus blocking the online IPs on the server port);
    // closing a single x-ui "session" from here stays a no-op by design.
    public Task CloseConnectionBySessionId(ServerEntity radius, ServerEntity nas, string session_id)
    {
        Log.Warning("x-ui per-session close is not available yet: (realm-id={0}, nas-id={1}, session-id={2})",
            radius.RealmId, nas.Id, session_id);

        return Task.CompletedTask;
    }

    public Task CloseConnectionByUsername(ServerEntity radius, string username)
    {
        Log.Warning("x-ui per-session close is not available yet: (realm-id={0}, username={1})",
            radius.RealmId, username);

        return Task.CompletedTask;
    }

    public Task<List<TrafficDataBinding>> GetTrafficData(ServerEntity radius, DateTime? index)
    {
        return Task.FromResult(new List<TrafficDataBinding>());
    }

    // Docs/39 D9: the x-ui data plane has no first-auth semantics — a pending
    // first-auth renewal can never live there, so the answer is always empty
    public Task<List<FirstAuthEndTimesBinding>> GetFirstAuthEndTimes(ServerEntity radius, IEnumerable<FirstAuthQuery> queries)
    {
        return Task.FromResult(new List<FirstAuthEndTimesBinding>());
    }
}
