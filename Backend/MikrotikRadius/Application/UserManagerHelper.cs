using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Tik4net;
using tik4net;
using tik4net.Objects;

namespace PhotonBypass.Mikrotik.Radius.Application;

public static class UserManagerHelper
{
    /// <summary>
    /// D6 (Docs/37): the burst window, mirroring the operator's
    /// <c>limit-speed-open-8to4</c> row in
    /// <c>Archive/limitation-14050913-example.rsc</c>.
    /// </summary>
    private const string BurstTime = "20s";

    public static HashSet<string> CheckLimitations(this ITikConnection connection, RenewalEntity renewal)
    {
        var limitations = new HashSet<string>();

        // Check Speed
        if (renewal.RateLimitInMeg.HasValue)
        {
            limitations.Add(connection.CheckRateLimit(renewal.RateLimitInMeg.Value, renewal.RateLimitBurstInMeg));
        }

        // Check Traffic
        if (renewal.TrafficLimit.HasValue)
        {
            limitations.Add(connection.CheckTrafficLimit(renewal.TrafficLimit.Value));
        }

        return limitations;
    }

    public static bool GetProfile(this ITikConnection connection, int? days, long? traffic, int? rate, int? burst, bool first_auth,
        int? connections, out ProfileModel profile)
    {
        var profile_name = ProfileNameOf(days, traffic, rate, burst, first_auth, connections);

        profile = connection.LoadList<ProfileModel>(
                TikParam.Equal<ProfileModel>(nameof(ProfileModel.Name), profile_name))?
            .FirstOrDefault()!;

        if (profile != null)
        {
            return true;
        }

        profile = new ProfileModel
        {
            Name = profile_name,
            Validity = days.HasValue ? $"{days}d 00:00:00" : "unlimited",
            NameForUsers = GetNameForUser(days, traffic, rate, burst, first_auth),
            StartsWhen = first_auth
                ? ProfileModel.StartsWhenType.FirstAuth
                : ProfileModel.StartsWhenType.Assigned,
            // Docs/50 D6: the connection count rides the profile, never the user row
            OverrideSharedUsers = OverrideSharedUsersOf(connections),
        };

        return false;
    }

    /// <summary>
    /// Returns the profile name for the given axes, creating the row when the
    /// router does not have it. <paramref name="row_existed"/> tells the caller
    /// whether a same-named row was adopted instead of created — the sync log
    /// relies on it (an adopted row is never verified for its starts-when).
    /// </summary>
    public static string CheckProfile(this ITikConnection connection, int? days, long? traffic, int? rate, int? burst, bool first_auth,
        int? connections, out bool row_existed)
    {
        if (connection.GetProfile(days, traffic, rate, burst, first_auth, connections, out var profile))
        {
            row_existed = true;
            return profile.Name;
        }

        connection.Save(profile);

        row_existed = false;

        return profile.Name;
    }

    public static void GetLimitationAssignment(this ITikConnection connection, string profile_name, HashSet<string> limitations,
        out List<ProfileLimitationModel> adding_list, out List<ProfileLimitationModel> removing_list)
    {
        var profile_field_filter =
            TikParam.Equal<ProfileLimitationModel>(nameof(ProfileLimitationModel.Profile), profile_name);
        var assignments_dictionary = connection.LoadList<ProfileLimitationModel>(profile_field_filter)?
            .ToDictionary(x => x.Limitation) ?? [];

        adding_list = limitations
            .Where(name => !assignments_dictionary.ContainsKey(name))
            .Select(limitation_name => new ProfileLimitationModel
            {
                Profile = profile_name,
                Limitation = limitation_name,
            })
            .ToList();

        removing_list = assignments_dictionary.Where(assignment => !limitations.Contains(assignment.Key))
            .Select(assignment => assignment.Value)
            .ToList();
    }

    public static void CheckLimitationAssignment(this ITikConnection connection, string profile_name, HashSet<string> limitations)
    {
        connection.GetLimitationAssignment(profile_name, limitations, out var adding_list, out var removing_list);

        foreach (var add in adding_list)
        {
            connection.Save(add);
        }

        foreach (var remove in removing_list)
        {
            connection.Delete(remove);
        }
    }

    public static bool GetUser(this ITikConnection connection, VpnAccountEntity account, int shared_user,
        out UserModel user)
    {
        var no_need_to_save = true;
        user = connection.GetUser(account.Username)
               ?? new UserModel
               {
                   Name = account.Username,
                   Password = account.VpnPassword,
               };

        if (user.Id == null)
        {
            no_need_to_save = false;
        }

        if (user.Disabled)
        {
            user.Disabled = false;
            no_need_to_save = false;
        }

        // Docs/50 D6 (2026-12-26): the user-level shared-users is written only when the user
        // is created. Every profile carries its own override; the legacy cohort's rows (no
        // override) keep obeying the value the legacy head was pushed with.
        if (user.Id == null && user.SharedUsers != shared_user)
        {
            user.SharedUsers = shared_user;
            no_need_to_save = false;
        }

        return no_need_to_save;
    }

    public static void CheckUser(this ITikConnection connection, VpnAccountEntity account, int shared_user)
    {
        if (!connection.GetUser(account, shared_user, out var user))
        {
            connection.Save(user);
        }
    }

    public static UserModel? GetUser(this ITikConnection connection, string username)
    {
        var username_filter = TikParam.Equal<UserModel>(nameof(UserModel.Name), username);
        return connection.LoadList<UserModel>(username_filter).FirstOrDefault();
    }

    public static void AssignUserProfile(this ITikConnection connection, string username, string profile_name)
    {
        connection.Save(new UserProfileModel
        {
            Username = username,
            Profile = profile_name,
        });
    }

    public static string FirstAuthRenewalComment(int renewal_id) => $"photon-renewal:{renewal_id}";

    /// <summary>
    /// D3 (Docs/37) + D6 (Docs/50): <c>profile-u{n}[-tr{GB}G][-ex{days}d][-sp[{burst}M]{rate}M]-(fa|as)</c>,
    /// <c>-u0</c> for unlimited connections. Gigabytes are integer 1024³, so two quotas inside
    /// one gigabyte share a name. D4 (Docs/39): starts-when lives on the profile row. The
    /// assigned twin ends <c>-as</c> and the first-auth twin <c>-fa</c> — never the same name.
    /// </summary>
    public static string ProfileNameOf(int? days, long? traffic, int? rate, int? burst, bool first_auth, int? connections)
    {
        var profile_name = $"profile-u{connections ?? 0}";

        if (traffic.HasValue)
        {
            profile_name += $"-tr{traffic.Value / StaticValues.BytesInGigLong}G";
        }

        if (days.HasValue)
        {
            profile_name += $"-ex{days.Value}d";
        }

        if (rate.HasValue)
        {
            profile_name += "-sp";

            // D1 (Docs/37): the burst rides the profile name before its base
            if (burst.HasValue)
            {
                profile_name += $"{burst.Value}M";
            }

            profile_name += $"{rate.Value}M";
        }

        if (first_auth)
        {
            profile_name += "-fa";
        }
        else
        {
            profile_name += "-as";
        }

        return profile_name;
    }

    /// <summary>
    /// The pre-D6 name (no connection segment) of a grant assigned before 2026-12-26 — the
    /// first-auth read-back falls back to it when the <c>-u{n}</c> name finds no row.
    /// </summary>
    public static string LegacyProfileNameOf(int? days, long? traffic, int? rate, int? burst, bool first_auth)
    {
        return "profile" + ProfileNameOf(days, traffic, rate, burst, first_auth, 0)["profile-u0".Length..];
    }

    /// <summary>
    /// Docs/50 D6: the profile's <c>override-shared-users</c> — the grant's count, or the
    /// RouterOS unlimited literal for a NULL count.
    /// </summary>
    public static string OverrideSharedUsersOf(int? connections)
    {
        return connections?.ToString() ?? UnlimitedSharedUsers;
    }

    /// <summary>RouterOS spells an unlimited shared-users count as the largest 32-bit value.</summary>
    public const string UnlimitedSharedUsers = "4294967295";

    /// <summary>
    /// Removes the user's assignment of one profile (Docs/50 D8, 2026-12-26): a grant the panel
    /// shows ended must stop answering on the router — required on versions where a first-auth
    /// profile never leaves <c>waiting</c>. Answers how many rows were removed.
    /// </summary>
    public static int RemoveUserProfile(this ITikConnection connection, string username, string profile_name)
    {
        var rows = connection.LoadList<UserProfileModel>(
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), username),
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Profile), profile_name))?.ToList() ?? [];

        foreach (var row in rows)
        {
            connection.Delete(row);
        }

        return rows.Count;
    }

    /// <summary>
    /// D3 (Docs/37): <c>limit-speed-{rate}Mb</c>, or
    /// <c>limit-speed-{burst}Mb-{rate}Mb</c> when a burst is set.
    /// The base stays in the name either way — without it every non-burst
    /// rate would share <c>limit-speed</c> and the second check-then-save
    /// would keep the first rate.
    /// </summary>
    public static string RateLimitationName(int rate, int? burst)
    {
        return burst.HasValue
            ? $"limit-speed-{burst.Value}Mb-{rate}Mb"
            : $"limit-speed-{rate}Mb";
    }

    /// <summary>
    /// D3 (Docs/37): <c>limit-traffic-{gigabytes}GB</c>, integer 1024³.
    /// </summary>
    public static string TrafficLimitationName(long bytes)
    {
        return $"limit-traffic-{bytes / StaticValues.BytesInGigLong}GB";
    }

    public static bool GetRateLimit(this ITikConnection connection, int rate, int? burst, out LimitationModel limitation)
    {
        // D2/D6 (Docs/37): the burst never changes the base — same rate
        // fields, plus burst = rate, threshold = base, time = 20s; the
        // symmetric rx/tx of the operator's open-8to4 row
        var limitation_name = RateLimitationName(rate, burst);
        limitation = connection.LoadList<LimitationModel>(
                TikParam.Equal<LimitationModel>(nameof(LimitationModel.Name),
                    limitation_name))?
            .FirstOrDefault()!;

        if (limitation != null)
        {
            return true;
        }

        limitation = new LimitationModel
        {
            Name = limitation_name,
            RateLimitTx = $"{rate}M",
            RateLimitRx = $"{rate}M",
        };

        if (burst.HasValue)
        {
            limitation.RateLimitBurstTx = $"{burst}M";
            limitation.RateLimitBurstRx = $"{burst}M";
            limitation.RateLimitBurstThresholdTx = $"{rate}M";
            limitation.RateLimitBurstThresholdRx = $"{rate}M";
            limitation.RateLimitBurstTimeTx = BurstTime;
            limitation.RateLimitBurstTimeRx = BurstTime;
        }

        return false;
    }

    private static string CheckRateLimit(this ITikConnection connection, int rate, int? burst)
    {
        if (connection.GetRateLimit(rate, burst, out var limitation)) return limitation.Name;

        connection.Save(limitation);

        return limitation.Name;
    }

    public static bool GetTrafficLimit(this ITikConnection connection, long bytes, out LimitationModel limitation)
    {
        var limitation_name = TrafficLimitationName(bytes);
        limitation = connection.LoadList<LimitationModel>(
                TikParam.Equal<LimitationModel>(nameof(LimitationModel.Name),
                    limitation_name))?
            .FirstOrDefault()!;

        if (limitation != null)
        {
            return true;
        }

        limitation = new LimitationModel
        {
            Name = limitation_name,
            TransferLimit = bytes,
        };

        return false;
    }

    private static string CheckTrafficLimit(this ITikConnection connection, long bytes)
    {
        if (connection.GetTrafficLimit(bytes, out var limitation)) return limitation.Name;

        connection.Save(limitation);

        return limitation.Name;
    }

    private static string GetNameForUser(int? days, long? bytes, int? speed, int? burst, bool first_auth)
    {
        var profile_name = string.Empty;

        if (bytes.HasValue)
        {
            profile_name += $" {bytes.Value / StaticValues.BytesInGigDouble:0.##} Gigabytes";
        }

        if (days.HasValue)
        {
            profile_name += $" {days} Days";
        }

        if (speed.HasValue)
        {
            if (burst.HasValue)
            {
                profile_name += $" {burst} mbit/s ({speed} mbit/s download)";
            }
            else
            {
                profile_name += $" {speed} mbit/s";
            }
        }

        // D4 (Docs/39): the operator must tell the two twins apart in the router lists
        if (first_auth)
        {
            profile_name += ", starts on first use";
        }

        return profile_name.Length == 0 ? "Unlimited" : profile_name.Remove(0, 1);
    }
}