using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using tik4net;
using tik4net.Objects;

namespace PhotonBypass.Mikrotik.Radius.Application;

/// <summary>
/// Reads of one User Manager share a per-server token, so a dashboard read
/// queues behind the hourly traffic read instead of opening a second
/// connection. The dashboard gives up after <see cref="ActiveConnectionWait"/>;
/// the hourly read waits the scan out. Password, activation and session-close
/// calls do not take the token.
/// </summary>
public class SessionRadiusSyncUserManagerService(
    ITik4NetHandler handler,
    ResourceSynchronization synchronization) : IInfraSessionRadiusSyncService
{
    /// <summary>How long a dashboard read queues for the per-server token.</summary>
    public static readonly TimeSpan ActiveConnectionWait = TimeSpan.FromSeconds(5);

    private static readonly string CloseSessionCommand =
        TikEntityMetadataCache.GetMetadata<SessionModel>().EntityPath + "/close-session";

    public async Task<List<UserConnectionBinding>> GetActiveConnections(ServerEntity radius, string username)
    {
        if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
        {
            throw new Exception("Username is not valid");
        }

        using var token = await ReadToken(radius.Name);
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
        // No short ceiling: a dashboard scan can hold the token for about ten
        // seconds, and this hourly read has to outlast that.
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

    public async Task<List<FirstAuthEndTimesBinding>> GetFirstAuthEndTimes(ServerEntity radius, IEnumerable<FirstAuthQuery> queries)
    {
        var query_list = queries
            .Where(query => !string.IsNullOrEmpty(query.Username) && InjectionRegex.Username().Match(query.Username).Success)
            .ToList();

        if (query_list.Count == 0) return [];

        // a read, like the hourly traffic scan: it queues behind the dashboard
        // reads and takes the per-server token without a cap
        using var token = await synchronization.GetToken(radius.Name);
        using var connection = await handler.ConnectTo(radius);

        var result = new List<FirstAuthEndTimesBinding>();

        foreach (var query in query_list)
        {
            // Docs/39 D13: match the exact assignment for this renewal. Legacy
            // untagged rows are accepted only when the user/profile pair is unique.
            var profile_name = UserManagerHelper.ProfileNameOf(query.Days, query.TrafficBytes, query.Rate, query.Burst,
                first_auth: true, query.Connections);

            var rows = connection.LoadList<UserProfileModel>(
                TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), query.Username),
                TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Profile), profile_name)).ToList();

            // Docs/50 D6: a grant assigned before the -u{n} segment keeps its old profile name
            if (rows.Count == 0)
            {
                var legacy_name = UserManagerHelper.LegacyProfileNameOf(query.Days, query.TrafficBytes, query.Rate,
                    query.Burst, first_auth: true);

                rows = [.. connection.LoadList<UserProfileModel>(
                    TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), query.Username),
                    TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Profile), legacy_name))];
            }

            var renewal_comment = UserManagerHelper.FirstAuthRenewalComment(query.RenewalId);
            var tagged_rows = rows.Where(row => row.Comment == renewal_comment).ToArray();
            var assignment = tagged_rows.Length == 1
                ? tagged_rows[0]
                : tagged_rows.Length == 0 && rows.Count == 1 && string.IsNullOrEmpty(rows[0].Comment)
                    ? rows[0]
                    : null;

            // A waiting profile answers not-yet-running; only a parsed end-time
            // on the renewal's own assignment can correct the panel deadline.
            var end_time = assignment?.EndTimeAsDate();

            if (end_time.HasValue)
            {
                result.Add(new FirstAuthEndTimesBinding
                {
                    RenewalId = query.RenewalId,
                    Username = query.Username,
                    EndTime = end_time.Value,
                });
            }
        }

        return result;
    }

    /// <summary>
    /// Docs/43 D3: the User Manager traffic read is a realm-wide, watermark-based
    /// session scan (Docs/27); an on-demand sync of one account is the recorded
    /// follow-up, so the data plane reports no ability.
    /// </summary>
    public DataPlaneAbility Abilities => DataPlaneAbility.None;

    public Task<TrafficRefreshOutcome> RefreshAccountTraffic(ServerEntity radius, VpnAccountEntity account)
    {
        return Task.FromResult(TrafficRefreshOutcome.Unsupported);
    }

    private async Task<ResourceSynchronization.Token> ReadToken(string name)
    {
        try
        {
            return await synchronization.GetToken(name, ActiveConnectionWait);
        }
        catch (ResourceSynchronization.WaitExpiredException expired)
        {
            throw new UserException("چند ثانیه بعد دوباره تلاش کنید.", expired);
        }
    }
}
