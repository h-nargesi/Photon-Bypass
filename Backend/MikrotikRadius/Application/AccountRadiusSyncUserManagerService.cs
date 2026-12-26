using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using Log = Serilog.Log;
using tik4net.Objects;

namespace PhotonBypass.Mikrotik.Radius.Application;

public class AccountRadiusSyncUserManagerService(ITik4NetHandler handler, ResourceSynchronization synchronization)
    : IInfraAccountRadiusSyncService
{
    public async Task RemoveUsers(ServerEntity radius, IEnumerable<string> usernames)
    {
        using var connection = await handler.ConnectTo(radius);

        foreach (var username in usernames)
        {
            if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
            {
                continue;
            }

            //var session_list = connection.LoadList<SessionModel>(
            //    TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username));

            //foreach (var session in session_list)
            //    connection.Delete(session);

            //var user_profiles = connection.LoadList<UserProfileModel>(
            //    TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), username));

            //foreach (var profile in user_profiles)
            //    connection.Delete(profile);

            var users = connection.LoadList<UserModel>(
                TikParam.Equal<UserModel>(nameof(UserModel.Name), username));

            foreach (var user in users)
                connection.Delete(user);
        }
    }

    public async Task<List<string>> SweepDeactivateUsers(ServerEntity radius, HashSet<string> usernames)
    {
        if (usernames.Count == 0) return [];

        var field_name = TikParam.GetFieldName<UserModel>(nameof(UserModel.Disabled)) ??
                         throw new Exception("The 'Disabled' TikProperty not found in 'UserModel'.");

        using var connection = await handler.ConnectTo(radius);

        var disabled = new List<string>();

        foreach (var user in connection.LoadAll<UserModel>() ?? [])
        {
            if (string.IsNullOrEmpty(user.Name) ||
                !usernames.Contains(user.Name) ||
                user.Disabled)
            {
                continue;
            }

            user.Disabled = true;

            connection.Save(user, [field_name]);

            disabled.Add(user.Name);
        }

        return disabled;
    }

    public async Task DeactivateUser(ServerEntity radius, IEnumerable<string> usernames)
    {
        var field_name = TikParam.GetFieldName<UserModel>(nameof(UserModel.Disabled)) ??
                         throw new Exception("The 'Disabled' TikProperty not found in 'UserModel'.");

        using var connection = await handler.ConnectTo(radius);

        foreach (var username in usernames)
        {
            if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
            {
                continue;
            }

            var user = connection.LoadList<UserModel>(
                    TikParam.Equal<UserModel>(nameof(UserModel.Name), username))?
                .FirstOrDefault();

            if (user == null || user.Disabled)
            {
                continue;
            }

            user.Disabled = true;

            connection.Save(user, [field_name]);
        }
    }

    public async Task ActivateUser(ServerEntity radius, IEnumerable<string> usernames)
    {
        var field_name = TikParam.GetFieldName<UserModel>(nameof(UserModel.Disabled)) ??
                         throw new Exception("The 'Disabled' TikProperty not found in 'UserModel'.");

        using var connection = await handler.ConnectTo(radius);

        foreach (var username in usernames)
        {
            if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
            {
                continue;
            }

            var user = connection.LoadList<UserModel>(
                    TikParam.Equal<UserModel>(nameof(UserModel.Name), username))?
                .FirstOrDefault();

            if (user == null || !user.Disabled)
            {
                continue;
            }

            user.Disabled = false;

            connection.Save(user, [field_name]);
        }
    }

    public async Task SyncUserAndActive(ServerEntity radius, VpnAccountEntity account, RenewalEntity renewal)
    {
        using var connection = await handler.ConnectTo(radius);

        string profile_name;

        // D5 (Docs/37): the limitation/profile/assignment rows are shared by
        // every account of the server, and each step is a check-then-save —
        // the per-server token keeps two concurrent settlements from
        // interleaving their pairs. In-process only, uncapped wait, and a
        // key of its own: the session-sync read token (radius.Name) is never
        // taken here, so the hourly traffic read never queues behind writes.
        using (var token = await synchronization.GetToken($"user-manager-config:{radius.Id}"))
        {
            // check limitation (just by name)
            var limitation_names = connection.CheckLimitations(renewal);

            // check profile (just by name) — the first-auth twin carries its own
            // name and starts-when (Docs/39 D4)
            profile_name = connection.CheckProfile(renewal.TimeLimitInDays, renewal.TrafficLimit,
                renewal.RateLimitInMeg, renewal.RateLimitBurstInMeg, renewal.FirstAuth, renewal.SimultaneousUser,
                out var row_existed);

            // the live check of TODO.md ("first-auth is not set on Mikrotik"):
            // the exact profile row this user is bound to, to compare against
            // the router's /user-manager/profile print — "existing" on the
            // first purchase of a shape means a same-named row was adopted
            // without its starts-when ever being verified
            Log.Information("UserManager profile assignment: radius={0}, user={1}, profile={2}, starts-when={3}, row={4}",
                radius.Name, account.Username, profile_name,
                renewal.FirstAuth ? "first-auth" : "assigned",
                row_existed ? "existing" : "created");

            // check profile-limitation assignment (just by name)
            connection.CheckLimitationAssignment(profile_name, limitation_names);
        }

        // check user
        connection.CheckUser(account, renewal.SimultaneousUser ?? 0);

        // assign user to profile
        connection.AssignUserProfile(account.Username, profile_name);
    }

    public async Task RetireGrant(ServerEntity radius, VpnAccountEntity account, RenewalEntity ended,
        IReadOnlyCollection<RenewalEntity> keep)
    {
        if (string.IsNullOrEmpty(account.Username) || !InjectionRegex.Username().Match(account.Username).Success) return;

        var ended_names = ProfileNamesOf(ended);

        // two grants of the same shape share one profile row: never remove what a kept grant needs
        if (keep.SelectMany(ProfileNamesOf).Intersect(ended_names).Any()) return;

        using var connection = await handler.ConnectTo(radius);

        var removed = ended_names.Sum(name => connection.RemoveUserProfile(account.Username, name));

        if (removed > 0)
        {
            Log.Information("UserManager retired grant {RenewalId} of {Username}: {Removed} assignment(s) removed",
                ended.Id, account.Username, removed);
        }
    }

    /// <summary>The grant's profile name, plus the pre-D6 name a grant assigned before 2026-12-26 may carry.</summary>
    private static string[] ProfileNamesOf(RenewalEntity renewal)
    {
        return
        [
            UserManagerHelper.ProfileNameOf(renewal.TimeLimitInDays, renewal.TrafficLimit, renewal.RateLimitInMeg,
                renewal.RateLimitBurstInMeg, renewal.FirstAuth, renewal.SimultaneousUser),
            UserManagerHelper.LegacyProfileNameOf(renewal.TimeLimitInDays, renewal.TrafficLimit, renewal.RateLimitInMeg,
                renewal.RateLimitBurstInMeg, renewal.FirstAuth),
        ];
    }

    public async Task<string> ChangeVpnPassword(ServerEntity radius, string username, string password)
    {
        if (string.IsNullOrEmpty(username) || !InjectionRegex.Username().Match(username).Success)
        {
            throw new Exception("Username is not valid");
        }

        var password_field_name = TikParam.GetFieldName<UserModel>(nameof(UserModel.Password)) ??
                                  throw new Exception("The 'Password' TikProperty not found in 'UserModel'.");

        using var connection = await handler.ConnectTo(radius);

        var username_param = TikParam.Equal<UserModel>(nameof(UserModel.Name), username);
        var user = connection.LoadList<UserModel>(username_param)?.FirstOrDefault() ??
                   throw new Exception($"User not found: ({username}).");

        user.Password = password;

        connection.Save(user, [password_field_name]);

        return password;
    }
}