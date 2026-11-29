using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using tik4net;
using tik4net.Objects;

namespace PhotonBypass.Mikrotik.Radius.Application;

/// <summary>
/// One User Manager API connection at a time per server. A second connection
/// through the same SSH forward stalls while the first is still reading, and
/// the 15s open timeout then drops that tunnel out from under the read.
/// The token is the one account sync already holds, keyed by server name.
/// </summary>
public class SessionRadiusSyncUserManagerService(
    ITik4NetHandler handler,
    ResourceSynchronization synchronization) : IInfraSessionRadiusSyncService
{
    private static readonly string CloseSessionCommand =
        TikEntityMetadataCache.GetMetadata<SessionModel>().EntityPath + "/close-session";

    public async Task<List<UserConnectionBinding>> GetActiveConnections(ServerEntity radius, string username)
    {
        if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
        {
            throw new Exception("Username is not valid");
        }

        using var token = await synchronization.GetToken(radius.Name);
        using var connection = await handler.ConnectTo(radius);

        var session_list = connection.LoadList<SessionModel>(
            TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username),
            TikParam.Equal<SessionModel>(nameof(SessionModel.Active), "yes"));

        return [.. session_list.Select(session => new UserConnectionBinding
        {
            CallerId = session.CallerId ?? string.Empty,
            NasIpAddress = session.NasIpAddress ?? string.Empty,
            SessionId = session.SessionId ?? string.Empty,
            State = session.Active == "yes" ? ConnectionState.Up : ConnectionState.Down,
            UpTime = TikTimeHelper.FromTikTimeToTimeSpan(session.UpTime ?? string.Empty),
            Username = session.Username ?? string.Empty,
        })];
    }

    public async Task CloseConnectionBySessionId(ServerEntity radius, ServerEntity nas, string session_id)
    {
        if (string.IsNullOrEmpty(session_id) || !InjectionRegex.SessionId().Match(session_id).Success)
        {
            throw new Exception("Session id is not valid");
        }

        using var token = await synchronization.GetToken(radius.Name);
        using var connection = await handler.ConnectTo(radius);

        var session_list = connection.LoadList<SessionModel>(
            TikParam.Equal<SessionModel>(nameof(SessionModel.SessionId), session_id))
            .ToList();

        foreach (var session in session_list)
        {
            connection.ExecuteNonQuery(CloseSessionCommand,
                TikParam.Equal<SessionModel>(nameof(SessionModel.Id), $"*{session.Id}"));
        }
    }

    public async Task CloseConnectionByUsername(ServerEntity radius, string username)
    {
        if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
        {
            throw new Exception("Username is not valid");
        }

        using var token = await synchronization.GetToken(radius.Name);
        using var connection = await handler.ConnectTo(radius);

        var session_list = connection.LoadList<SessionModel>(
            TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username));

        foreach (var session in session_list)
        {
            connection.ExecuteNonQuery(CloseSessionCommand,
                TikParam.Equal<SessionModel>(nameof(SessionModel.Id), $"*{session.Id}"));
        }
    }

    public async Task<List<TrafficDataBinding>> GetTrafficData(ServerEntity radius, DateTime? index)
    {
        using var token = await synchronization.GetToken(radius.Name);
        using var connection = await handler.ConnectTo(radius);

        var parameters = new List<ITikCommandParameter>();
        if (index.HasValue)
            parameters.Add(TikParam.Greater<SessionModel>(nameof(SessionModel.Started), index.Value.AddSeconds(-1).ToString("s")));

        var data = connection.LoadList<SessionModel>([.. parameters]).ToList();

        return data
            .Select(session => new TrafficDataBinding
            {
                SessionId = session.SessionId ?? string.Empty,
                Username = session.Username ?? string.Empty,
                NasIpAddress = session.NasIpAddress,
                StartSession = DateTime.Parse(session.Started ?? string.Empty),
                EndSession = string.IsNullOrEmpty(session.Ended) ? null : DateTime.Parse(session.Ended),
                DataIn = session.Download,
                DataOut = session.Upload,
            })
            .ToList();
    }
}
