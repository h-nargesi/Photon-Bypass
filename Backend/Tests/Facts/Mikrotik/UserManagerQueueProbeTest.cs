using System.Net;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Application;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using PhotonBypass.ServerBridge.Tunnel;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using tik4net;
using tik4net.Objects;
using Xunit.Abstractions;

namespace PhotonBypass.Test.Facts.Mikrotik;

/// <summary>
/// Queue probe on the Mikrotik-Base VM (Docs/50 D8). The sequential model queues grants in
/// the panel; whether User Manager can carry a queue on the router decides the push: the
/// whole queue as separate profiles, or the head only. The probe walks the panel's own
/// production path (<see cref="IInfraAccountRadiusSyncService.SyncUserAndActive"/>, twice —
/// exactly what two settled purchases do today: each purchase assigns its own profile row)
/// and records what the router answers at every step: the two assignment rows, the user,
/// the Access-Accept attributes and the rows again after the session lifecycle.
/// <para>
/// <b>Result (RouterOS 7.20.6, 2026-12-24):</b> both assigned ordinary profiles are
/// <c>running</c> right at assignment, each with its own end-time (assignment + validity);
/// the session lifecycle moves neither row; the user-level <c>shared-users</c> answers the
/// latest purchase. <b>User Manager does not run assigned profiles one after another</b> —
/// a pushed queued grant would burn its validity while it waits. <c>QueuesGrants</c> is
/// therefore false for UserManager and the push carries the head only (the facts below are
/// pinned; if a newer RouterOS ever answers <c>waiting</c> for the second row, this probe
/// fails and the decision re-evaluates).
/// </para>
/// Every printed line starts with <c>PROBE-Q</c>.
/// </summary>
[Collection(MikrotikBaseTestCollection.Name)]
[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public class UserManagerQueueProbeTest(ITestOutputHelper output) : OutSourceLevelServiceInitializer
{
    private const string VmKey = "Mikrotik-Base";

    private const string Probe = "PROBE-Q";

    private const long Traffic25G = 25L * 1073741824;

    private const long Traffic50G = 50L * 1073741824;

    /// <summary>The two purchases differ on every axis, so their rows and limits tell apart.</summary>
    private const int FirstDays = 30;

    private const int SecondDays = 10;

    private const int FirstRate = 4;

    private const int SecondRate = 8;

    /// <summary>How long the router gets between a packet and the re-read.</summary>
    private static readonly TimeSpan Visibility = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The router's and the host's clocks are not assumed to agree, so the probe compares
    /// the two end-times with each other and allows this slack.
    /// </summary>
    private static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(5);

    private static ServerEntity Router() => TestVmTunnel.Server(VmKey, TestVmTunnel.MikrotikServerId, ServerFeature.Radius);

    private static string FirstProfile => UserManagerHelper.ProfileNameOf(FirstDays, Traffic25G, FirstRate, null, first_auth: false, 1);

    private static string SecondProfile => UserManagerHelper.ProfileNameOf(SecondDays, Traffic50G, SecondRate, null, first_auth: false, 2);

    [Fact]
    public async Task TwoOrdinaryGrants_TheSecondProfileDoesNotWaitForTheFirst()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(VmKey, this);

        var router = Router();
        var nas = FakeNasRouter.NasAddress(VmKey);
        var endpoints = FakeNasRouter.RadiusEndpoints(VmKey);
        var username = FakeNasRouter.NewUsername();
        var session_id = FakeNasRouter.NewSessionId();

        try
        {
            A("router_os", (await TestVmAdmin.Run(VmKey, "/system resource print")).Output
                .Split('\n', '\r')
                .FirstOrDefault(line => line.Trim().StartsWith("version:"))?.Trim() ?? "unknown");

            await FakeNasRouter.AddAsync(VmKey, nas);

            var accounts = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);
            var account = new VpnAccountEntity { RealmId = 1, Username = username, VpnPassword = username };

            // the production path, twice — the panel's current push of a queued grant
            // (Docs/50 §1: one profile record per renewal on the server)
            await accounts.SyncUserAndActive(router, account, new RenewalEntity
            {
                SimultaneousUser = 1,
                TrafficLimit = Traffic25G,
                TimeLimitInDays = FirstDays,
                RateLimitInMeg = FirstRate,
            });

            await accounts.SyncUserAndActive(router, account, new RenewalEntity
            {
                SimultaneousUser = 2,
                TrafficLimit = Traffic50G,
                TimeLimitInDays = SecondDays,
                RateLimitInMeg = SecondRate,
            });

            using var connection = await scope.ServiceProvider.GetRequiredService<ITik4NetHandler>().ConnectTo(router);

            A("first_profile", FirstProfile);
            A("second_profile", SecondProfile);

            var rows = await RowsAsync(connection, username);

            A("rows_after_sync", Describe(rows));
            A("console_after_sync", await ConsoleAsync($"{UserProfileMenu} print detail without-paging where user={username}"));
            A("user_after_sync", await ConsoleAsync($"{UserMenu} print detail without-paging where name={username}"));

            // fact 1: every assigned ordinary profile starts its validity at assignment.
            // Both rows answer a real end-time, and the two end-times differ by exactly
            // the difference of the purchases — a profile held behind the first would
            // answer not-yet-running (the first-auth wording) or an end-time about
            // first + its own validity. The router does not queue: UserManager's
            // QueuesGrants is false and the push carries the head only.
            var first_row = rows.SingleOrDefault(row => row.Profile == FirstProfile);
            var second_row = rows.SingleOrDefault(row => row.Profile == SecondProfile);

            first_row.Should().NotBeNull($"the first purchase must be assigned ({FirstProfile})");
            second_row.Should().NotBeNull($"the second purchase must be assigned ({SecondProfile})");

            var first_end = first_row!.EndTimeAsDate();
            var second_end = second_row!.EndTimeAsDate();

            first_end.Should().NotBeNull("an assigned profile starts at assignment and answers a real end-time");
            second_end.Should().NotBeNull("the second assigned profile starts at assignment too — the router holds nothing behind the first (Docs/50 D8)");

            // pinned on 7.20.6 (if a newer RouterOS ever answers waiting here, the
            // queue probe re-evaluates and the head-only push with it)
            first_row.State.Should().Be("running");
            second_row.State.Should().Be("running");

            // both validity clocks run from the assignment moment
            var end_gap = first_end!.Value - second_end!.Value;
            var gap_error = (end_gap - TimeSpan.FromDays(FirstDays - SecondDays)).Duration();

            gap_error.Should().BeLessThan(ClockSlack,
                "the two end-times must differ by exactly the difference of the purchases");

            // fact 2 (Docs/50 D6): the user-level connection count answers the LATEST
            // purchase — it is one attribute for the whole user, so a per-grant count
            // needs the profile-level override, never this field
            connection.GetUser(username)!.SharedUsers.Should().Be(2);

            using var fake = new FakeNas(nas, FakeNasRouter.SharedSecret);

            // stepped exploration: which assignment serves a session, and whether the
            // lifecycle moves either row (the Describe lines record every answer)
            var access = await AccessAsync(fake, endpoints, username, "access_1");
            await SessionStepAsync(fake, endpoints, username, session_id, "start", AcctStatus.Start);

            await AccessAsync(fake, endpoints, username, "access_2");
            await SessionStepAsync(fake, endpoints, username, session_id, "interim", AcctStatus.InterimUpdate,
                new NasAccounting(1024 * 1024, 2048 * 1024, 60));

            await AccessAsync(fake, endpoints, username, "access_3");
            await SessionStepAsync(fake, endpoints, username, session_id, "stop", AcctStatus.Stop,
                new NasAccounting(1024 * 1024, 2048 * 1024, 90));

            // fact 3: a user with two assigned ordinary profiles authenticates
            access.Should().NotBeNull("the router must answer the access request");
            access!.Code.Should().Be(2, "two assigned profiles must not lock the user out");

            var final_rows = await RowsAsync(connection, username);

            A("rows_final", Describe(final_rows));
            A("console_final", await ConsoleAsync($"{UserProfileMenu} print detail without-paging where user={username}"));

            var sessions = await FakeNasRouter.SessionsAsync(scope, router,
                TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username));

            A("sessions_final", string.Join(", ", sessions.Select(session =>
                $"started={session.Started} ended={session.Ended ?? "open"} up={session.Upload} down={session.Download}")));
            A("console_sessions_final", await ConsoleAsync($"{SessionMenu} print detail without-paging where user={username}"));

            // fact 4 (pinned on 7.20.6): the session lifecycle moves neither row —
            // the queue is not advanced by usage, both clocks keep running
            var first_final = final_rows.Single(row => row.Profile == FirstProfile);
            var second_final = final_rows.Single(row => row.Profile == SecondProfile);

            first_final.EndTime.Should().Be(first_row.EndTime);
            second_final.EndTime.Should().Be(second_row.EndTime);
            first_final.State.Should().Be("running");
            second_final.State.Should().Be("running");

            // the fake NAS session is what the panel reads back as usage
            sessions.Should().NotBeEmpty();
        }
        finally
        {
            await CleanupAsync(scope, router, username, nas);
        }
    }

    /// <summary>One access request to every RADIUS endpoint, recording each answer's attributes.</summary>
    private async Task<RadiusReply?> AccessAsync(FakeNas fake, IPEndPoint[] endpoints, string username, string step)
    {
        RadiusReply? last = null;

        foreach (var endpoint in endpoints)
        {
            var reply = await fake.AccessAsync(endpoint, username, username);

            A($"{step}_{endpoint.Port}", Describe(reply));

            if (reply != null) last = reply;
        }

        return last;
    }

    /// <summary>One accounting packet to every endpoint, then the re-read of the assignment rows.</summary>
    private async Task SessionStepAsync(FakeNas fake, IPEndPoint[] endpoints, string username, string session_id,
        string step, AcctStatus status, NasAccounting? counters = null)
    {
        foreach (var endpoint in endpoints)
        {
            A($"{step}_{endpoint.Port}", Describe(await fake.AccountingAsync(endpoint, status, username, session_id, counters)));
        }

        await Task.Delay(Visibility);

        A($"rows_after_{step}", await ConsoleAsync($"{UserProfileMenu} print detail without-paging where user={username}"));
    }

    private static async Task<List<UserProfileModel>> RowsAsync(ITikConnection connection, string username)
    {
        return [.. connection.LoadList<UserProfileModel>(
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), username))];
    }

    private static string Describe(IEnumerable<UserProfileModel> rows) => string.Join(" | ", rows.Select(row =>
        $"{row.Profile}: end-time={row.EndTime ?? "empty"} ({row.EndTimeAsDate()?.ToString("yyyy-MM-dd HH:mm:ss") ?? "not-a-date"}) state={row.State ?? "none"}"));

    private static string Describe(RadiusReply? reply) =>
        reply == null
            ? "no-reply"
            : $"code={reply.Code} from={reply.Address}:{reply.Port} attrs=[{string.Join(", ", reply.Attributes.Select(attribute => attribute.Describe()))}]";

    private async Task CleanupAsync(IServiceScope scope, ServerEntity router, string username, IPAddress nas)
    {
        // every step runs even when an earlier one failed: a leftover leaks into the
        // next test of the run (Docs/27 §9). Sessions go by their NAS address — the
        // same filter the sanctioned cleanup helper uses (FakeNasProbe.CleanupAsync).
        await GuardAsync("remove_sessions", () => TestVmAdmin.Run(
            VmKey, $"{SessionMenu} remove [find where nas-ip-address={nas}]"));
        await GuardAsync("remove_user_profiles", () => TestVmAdmin.Run(
            VmKey, $"{UserProfileMenu} remove [find where user={username}]"));
        await GuardAsync("remove_users", () => FakeNasRouter.RemoveUsersAsync(scope, router, [username]));
        await GuardAsync("remove_router_entry", () => FakeNasRouter.RemoveAsync(VmKey));

        A("cleanup_leftovers", $"sessions={await CountAsync($"{SessionMenu} print count-only where nas-ip-address={nas}")} " +
                               $"user_profiles={await CountAsync($"{UserProfileMenu} print count-only where user={username}")}");
    }

    private async Task GuardAsync(string step, Func<Task> action)
    {
        try
        {
            await action();

            A($"cleanup_{step}", "ok");
        }
        catch (Exception error)
        {
            A($"cleanup_{step}", $"FAILED: {error.Message}");
        }
    }

    private async Task<int> CountAsync(string command)
    {
        try
        {
            return FakeNasRouter.CountOnly((await TestVmAdmin.Run(VmKey, command)).Output);
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static async Task<string> ConsoleAsync(string command) =>
        (await TestVmAdmin.Run(VmKey, command)).Output.Replace("\r", string.Empty);

    private const string UserProfileMenu = "/user-manager/user-profile";

    private const string UserMenu = "/user-manager/user";

    private const string SessionMenu = "/user-manager/session";

    private void A(string key, object value) => output.WriteLine($"{Probe} | {key}={OneLine($"{value}")}");

    private static string OneLine(string value) => value.Replace("\r", string.Empty).Replace('\n', ' ');
}
