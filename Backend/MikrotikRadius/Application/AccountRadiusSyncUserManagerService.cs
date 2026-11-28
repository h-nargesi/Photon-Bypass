using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using tik4net.Objects;

namespace PhotonBypass.Mikrotik.Radius.Application;

public class AccountRadiusSyncUserManagerService(ITik4NetHandler handler, ResourceSynchronization synchronization) : IInfraAccountRadiusSyncService
{
    public async Task RemoveUsers(ServerEntity radius, IEnumerable<string> usernames)
    {
        using var token = await synchronization.GetToken(radius.Name);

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

        using var token = await synchronization.GetToken(radius.Name);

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

        using var token = await synchronization.GetToken(radius.Name);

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

        using var token = await synchronization.GetToken(radius.Name);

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
        using var token = await synchronization.GetToken(radius.Name);

        using var connection = await handler.ConnectTo(radius);

        // check limitation (just by name)
        var limitation_names = connection.CheckLimitations(renewal);

        // check profile (just by name)
        var profile_name =
            connection.CheckProfile(renewal.TimeLimitInDays, renewal.TrafficLimit, renewal.RateLimitInMeg);

        // check profile-limitation assignment (just by name)
        connection.CheckLimitationAssignment(profile_name, limitation_names);

        // check user
        connection.CheckUser(account, renewal.SimultaneousUser);

        // assign user to profile
        connection.AssignUserProfile(account.Username, profile_name);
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