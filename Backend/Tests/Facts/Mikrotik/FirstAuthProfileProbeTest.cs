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
/// First-auth profile probe on the Mikrotik-Base VM (Docs/39 phase 0). Records
/// everything the router answers through the panel's own production path
/// (SyncUserAndActive with a FirstAuth renewal) and through the fake NAS. It
/// asserts only what the activation-deadline design stands on: that a
/// <c>starts-when=first-auth</c> profile is assigned <c>waiting</c> with the
/// literal <c>not-yet-running</c> end-time, and that the router answers the
/// user's authentication. What starts the profile's validity — access,
/// accounting, or a later step — is what the stepped exploration records.
/// Every printed line starts with <c>PROBE-FA</c>.
/// </summary>
[Collection(MikrotikBaseTestCollection.Name)]
[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public class FirstAuthProfileProbeTest(ITestOutputHelper output) : OutSourceLevelServiceInitializer
{
    private const string VmKey = "Mikrotik-Base";

    private const string Probe = "PROBE-FA";

    /// <summary>The renewal the probe syncs — the production shape of an fa purchase.</summary>
    private const long Traffic25G = 25L * 1073741824;

    /// <summary>How long the router gets between a packet and the re-read.</summary>
    private static readonly TimeSpan ActivationVisibility = TimeSpan.FromSeconds(3);

    private static ServerEntity Router() => TestVmTunnel.Server(VmKey, TestVmTunnel.MikrotikServerId, ServerFeature.Radius);

    [Fact]
    public async Task FirstAuthProfile_EndTimeWaitsForTheFirstAuthentication()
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

            // the production path: the account sync creates the user (password =
            // username) and its -fa profile twin in one go, exactly as a settled
            // first-auth purchase does (Docs/39 D4)
            var accounts = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);

            await accounts.SyncUserAndActive(router,
                new VpnAccountEntity { RealmId = 1, Username = username, VpnPassword = username },
                new RenewalEntity
                {
                    SimultaneousUser = 1,
                    TrafficLimit = Traffic25G,
                    TimeLimitInDays = 10,
                    FirstAuth = true,
                    ExpirationDate = DateTime.Now.Date.AddDays(14),
                });

            using var connection = await scope.ServiceProvider.GetRequiredService<ITik4NetHandler>().ConnectTo(router);

            var fa_profile_name = UserManagerHelper.ProfileNameOf(10, Traffic25G, null, null, first_auth: true, 1);
            A("profile_name", fa_profile_name);

            var rows = await RowsAsync(connection, username);
            A("rows_after_sync", Describe(rows));
            A("console_after_sync", await ConsoleAsync($"{UserProfileMenu} print detail without-paging where user={username}"));

            // fact 1: the fa row waits — RouterOS answers end-time with the
            // literal not-yet-running, never a date, at assignment
            var fa_row = rows.Single(row => row.Profile == fa_profile_name);
            fa_row.State.Should().Be("waiting");
            fa_row.EndTime.Should().NotBeNullOrEmpty("a waiting first-auth row still answers a value");
            fa_row.EndTimeAsDate().Should().BeNull(
                "a first-auth profile must not start its validity window at assignment (Docs/39 D1)");

            using var fake = new FakeNas(nas, FakeNasRouter.SharedSecret);

            var accepted = false;

            // stepped exploration: which packet starts the profile's validity?
            // (the Describe lines record the router's answer at every step)
            await StepAsync(fake, connection, endpoints, username, session_id, "access_1",
                access: true, accepted: result => accepted |= result == 2);

            await StepAsync(fake, connection, endpoints, username, session_id, "start",
                access: false, status: AcctStatus.Start);

            await StepAsync(fake, connection, endpoints, username, session_id, "access_2", access: true);

            await StepAsync(fake, connection, endpoints, username, session_id, "interim",
                access: false, status: AcctStatus.InterimUpdate,
                counters: new NasAccounting(1024 * 1024, 2048 * 1024, 60));

            await StepAsync(fake, connection, endpoints, username, session_id, "access_3", access: true);

            await StepAsync(fake, connection, endpoints, username, session_id, "stop",
                access: false, status: AcctStatus.Stop,
                counters: new NasAccounting(1024 * 1024, 2048 * 1024, 90));

            // the final read: whatever the last step left on the router
            var final_rows = await RowsAsync(connection, username);
            A("rows_final", Describe(final_rows));
            A("console_final", await ConsoleAsync($"{UserProfileMenu} print detail without-paging where user={username}"));

            var sessions = await FakeNasRouter.SessionsAsync(scope, router,
                TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username));
            A("sessions_final", string.Join(", ", sessions.Select(session =>
                $"started={session.Started:yyyy-MM-dd HH:mm:ss} ended={session.Ended ?? "open"}")));

            // fact 2: the WAITING profile still authenticates and grants the
            // session — the user can use the VPN before the window starts
            accepted.Should().BeTrue("a waiting first-auth profile must accept the authentication (Docs/39 D7-fallback)");
            sessions.Should().NotBeEmpty("the fake NAS session is the panel-side activation signal (Docs/39 D7-fallback)");

            // fact 3 (pinned on 7.20.6 — if this ever turns green on a newer
            // RouterOS, the end-time read-back becomes the primary source
            // again and this pin re-evaluates): the profile never leaves
            // waiting through the RADIUS path, end-time answers
            // not-yet-running through the whole session lifecycle — hence the
            // panel-side fallback of Docs/39 D7
            var fa_final = final_rows.Single(row => row.Profile == fa_profile_name);
            fa_final.EndTimeAsDate().Should().BeNull(
                "on RouterOS 7.20.6 the first-auth profile never starts through RADIUS (Docs/39 §probe)");
            fa_final.State.Should().Be("waiting");
        }
        finally
        {
            await CleanupAsync(scope, router, username, nas);
        }
    }

    /// <summary>One exploration step: the packet, then the re-read of the fa row.</summary>
    private async Task StepAsync(FakeNas fake, ITikConnection connection, IPEndPoint[] endpoints,
        string username, string session_id, string step, bool access, AcctStatus? status = null,
        NasAccounting? counters = null, Action<byte>? accepted = null)
    {
        if (access)
        {
            foreach (var endpoint in endpoints)
            {
                var reply = await fake.AccessAsync(endpoint, username, username);

                A($"{step}_{endpoint.Port}", Describe(reply));

                if (reply != null) accepted?.Invoke((byte)reply.Code);
            }
        }
        else
        {
            foreach (var endpoint in endpoints)
            {
                A($"{step}_{endpoint.Port}", Describe(await fake.AccountingAsync(endpoint, status!.Value, username, session_id, counters)));
            }
        }

        await Task.Delay(ActivationVisibility);

        var rows = await RowsAsync(connection, username);
        A($"rows_after_{step}", Describe(rows));
    }

    private static async Task<List<UserProfileModel>> RowsAsync(ITikConnection connection, string username)
    {
        return [.. connection.LoadList<UserProfileModel>(
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), username))];
    }

    private static string Describe(IEnumerable<UserProfileModel> rows) => string.Join(" | ", rows.Select(row =>
        $"{row.Profile}: end-time={row.EndTime ?? "empty"} ({row.EndTimeAsDate()?.ToString("yyyy-MM-dd HH:mm:ss") ?? "not-a-date"}) state={row.State}"));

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

    private static string Describe(RadiusReply? reply) =>
        reply == null
            ? "no-reply"
            : $"code={reply.Code} from={reply.Address}:{reply.Port}";

    private const string UserProfileMenu = "/user-manager/user-profile";

    private const string SessionMenu = "/user-manager/session";

    private void A(string key, object value) => output.WriteLine($"{Probe} | {key}={OneLine($"{value}")}");

    private static string OneLine(string value) => value.Replace("\r", string.Empty).Replace('\n', ' ');
}
