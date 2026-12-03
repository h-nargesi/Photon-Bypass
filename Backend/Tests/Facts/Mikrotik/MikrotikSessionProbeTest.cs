using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Ssh;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using PhotonBypass.ServerBridge.Tunnel;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using tik4net;
using tik4net.Objects;
using Xunit.Abstractions;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Test.Facts.Mikrotik;

/// <summary>
/// Measurements on the User Manager session table of the Mikrotik-Base VM with the
/// fake NAS (Docs/27 §9). A probe records; it asserts only what the next plan stands
/// on: that the fake NAS produces a session row at all (probe A), and — probe B —
/// that the planted table is complete, that the API and the console agree on
/// <c>active=yes</c>, that the console's quoted date literal selects the rows after
/// the watermark, and that the cleanup of closed sessions leaves the users' totals
/// untouched. Every line it prints starts with <c>PROBE-</c> and a letter, so the
/// numbers can be copied into Docs/27 as they are.
/// </summary>
[Collection(MikrotikBaseTestCollection.Name)]
[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public class MikrotikSessionProbeTest(ITestOutputHelper output) : OutSourceLevelServiceInitializer
{
    private const string VmKey = "Mikrotik-Base";

    private const string ProbeA = "PROBE-A";

    private const string ProbeB = "PROBE-B";

    private const string SessionMenu = FakeNasProbe.SessionMenu;

    private const string UserMenu = FakeNasProbe.UserMenu;

    private const string ScriptMenu = "/system/script";

    private const string LogMenu = "/log";

    private const string RouterOsTimeFormat = "yyyy-MM-dd HH:mm:ss";

    private const string WrongSecret = "it-nas.wrong-secret";

    private const string CleanupScriptName = "um-session-cleanup-probe";

    /// <summary>Open rows: the sessions the cleanup must leave alone.</summary>
    private const int OpenRows = 8;

    private static readonly TimeSpan LongCommand = TimeSpan.FromMinutes(10);

    private static readonly Regex RowNumberPattern = new(@"^\s*(\d+)", RegexOptions.Multiline | RegexOptions.Compiled);

    private static ServerEntity Router() => TestVmTunnel.Server(VmKey, TestVmTunnel.MikrotikServerId, ServerFeature.Radius);

    [Fact]
    public async Task FakeNas_AccountingStart_OpensASession_AndStopClosesIt()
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
            await FakeNasRouter.AddAsync(VmKey, nas);
            await FakeNasRouter.CreateUserAsync(scope, router, username);

            A("routeros", (await ConsoleAsync(":put [/system/resource/get version]")).Trim());
            A("user_manager_settings", await ConsoleAsync("/user-manager print"));

            using var fake = new FakeNas(nas, FakeNasRouter.SharedSecret);

            A("nas_address", nas);
            A("nas_source_observed", FakeNas.ObserveSourceAddress(endpoints[0]));

            var start = new NasAccounting(1234, 5678, 0);
            var radius = await StartAsync(fake, endpoints, username, session_id, start, "start");

            var sessions = await FakeNasRouter.WaitForSessionsAsync(scope, router, username);

            A("api_rows_after_start", sessions.Count);
            Record("after_start", sessions);
            A("console_after_start", await ConsoleAsync($"{SessionMenu} print detail without-paging where user={username}"));

            var needed_access = false;

            if (sessions.Count == 0)
            {
                // the alternative path: a PAP Access-Request before the Start
                IPEndPoint? accepted = null;

                foreach (var endpoint in endpoints)
                {
                    var reply = await fake.AccessAsync(endpoint, username, username);

                    A($"access_port_{endpoint.Port}", Describe(reply));

                    if (accepted == null && reply != null) accepted = endpoint;
                }

                if (accepted != null)
                {
                    A("start_after_access", Describe(await fake.AccountingAsync(accepted, AcctStatus.Start, username, session_id, start)));

                    sessions = await FakeNasRouter.WaitForSessionsAsync(scope, router, username);

                    A("api_rows_after_access_start", sessions.Count);
                    Record("after_access_start", sessions);

                    needed_access = sessions.Count > 0;
                    radius ??= accepted;
                }
            }

            A("needed_access", needed_access);

            sessions.Should().NotBeEmpty(
                "the fake NAS is not viable: User Manager built no session from the accounting packets " +
                $"(ports {string.Join("/", endpoints.Select(endpoint => endpoint.Port))}, with or without a prior Access-Request)");

            radius.Should().NotBeNull();

            A("interim", Describe(await fake.AccountingAsync(radius!, AcctStatus.InterimUpdate, username, session_id, new NasAccounting(9_000_000, 18_000_000, 3_600))));

            Record("after_interim", await FakeNasRouter.WaitForSessionsAsync(scope, router, username));

            A("stop", Describe(await fake.AccountingAsync(radius!, AcctStatus.Stop, username, session_id, new NasAccounting(12_000_000, 24_000_000, 7_200))));

            await Task.Delay(TimeSpan.FromMilliseconds(300));

            var closed = await FakeNasRouter.SessionsAsync(scope, router, TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username));

            Record("after_stop", closed);
            A("console_after_stop", await ConsoleAsync($"{SessionMenu} print detail without-paging where user={username}"));

            closed.Should().Contain(session => session.Active != "true" && session.Active != "yes" && !string.IsNullOrEmpty(session.Ended),
                "a Stop must close the session and stamp its end");
        }
        finally
        {
            await RemoveUserAsync(scope, router, username);
        }
    }

    [Fact]
    public async Task FakeNas_WrongSecret_IsDropped()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(VmKey, this);

        var router = Router();
        var nas = FakeNasRouter.NasAddress(VmKey);
        var endpoints = FakeNasRouter.RadiusEndpoints(VmKey);
        var username = FakeNasRouter.NewUsername();
        var session_id = FakeNasRouter.NewSessionId();
        var counters = new NasAccounting(1_000, 2_000, 0);

        try
        {
            await FakeNasRouter.AddAsync(VmKey, nas);
            await FakeNasRouter.CreateUserAsync(scope, router, username);

            using var wrong = new FakeNas(nas, WrongSecret);

            foreach (var endpoint in endpoints)
                A($"wrong_secret_port_{endpoint.Port}", Describe(await wrong.AccountingAsync(endpoint, AcctStatus.Start, username, session_id, counters)));

            using var right = new FakeNas(nas, FakeNasRouter.SharedSecret);

            foreach (var endpoint in endpoints)
                A($"right_secret_port_{endpoint.Port}", Describe(await right.AccountingAsync(endpoint, AcctStatus.Start, username, session_id, counters)));

            var sessions = await FakeNasRouter.WaitForSessionsAsync(scope, router, username);

            A("api_rows_right_secret", sessions.Count(s => s.SessionId == session_id));
            A("api_rows_any", sessions.Count);
        }
        finally
        {
            await RemoveUserAsync(scope, router, username);
        }
    }

    [Fact]
    public async Task SessionTable_ScanFilterAndCleanup_AreMeasured()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(VmKey, this);

        var router = Router();
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();
        var nas = FakeNasRouter.NasAddress(VmKey);
        string[] users = [.. Enumerable.Range(0, FakeNasProbe.UserCount).Select(_ => FakeNasRouter.NewUsername())];
        var sessions = new FakeNasSessions(nas, FakeNasRouter.SharedSecret, FakeNasRouter.RadiusEndpoints(VmKey), users);
        (int Sessions, int Users, int Routers) leftovers = (-1, -1, -1);

        try
        {
            using var api = await handler.ConnectTo(router);
            using var admin = await TestVmAdmin.Open(VmKey);

            B("routeros", (await RunAsync(admin, ":put [/system/resource/get version]")).Trim());

            // 1. seeding: a calibration read at 1000 closed rows sizes N for a read of the target
            var planted = await FakeNasProbe.PlantAsync(VmKey, scope, router, users, sessions, async () => (await ReadAsync(api)).Count, B);

            var rows = planted.Rows;

            B("seed_open", FakeNasProbe.Seed(sessions, await sessions.AddOpenAsync(OpenRows)));

            using (var stray = new FakeNas(nas, FakeNasRouter.SharedSecret))
            {
                var reply = await stray.AccountingAsync(sessions.Radius, AcctStatus.Start,
                    $"{FakeNasRouter.UserPrefix}nobody.{Guid.NewGuid().ToString("N")[..6]}", FakeNasRouter.NewSessionId(), new NasAccounting(1, 2, 0));

                B("seed_unknown_user", Describe(reply));
            }

            // 2. validity
            var total = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only");

            total.Rows.Should().Be(rows + OpenRows, "the planted table must hold exactly the planted rows");

            B("count_total", total.Rows);

            var one = users[0];

            // 3. measurements on the N + K table: console scans without a transfer, API reads through the tunnel
            var baseline = await MedianMsAsync(() => Task.Run(() => admin.Execute(":put 1", LongCommand)));

            B("console_baseline_ms", $"{baseline:F0}");

            var b1 = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only where user=\"{one}\"");

            B("B1_console_count_user", Scan(b1, baseline, total.Rows));

            var b2 = await MedianAsync(() => ReadAsync(api));

            B("B2_api_unfiltered", b2.Reading);

            B("B3_api_user", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Username), one)))).Reading);
            B("B3_api_user_nobody", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Username), "it.nas.nobody")))).Reading);

            B("B4_api_user_active_yes", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Username), one), Equal(nameof(SessionModel.Active), "yes")))).Reading);
            B("B4_api_user_active_true", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Username), one), Equal(nameof(SessionModel.Active), "true")))).Reading);

            var active_yes = await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Active), "yes")));
            var active_true = await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Active), "true")));
            var active_console = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only where active=yes");

            B("B5_api_active_yes", active_yes.Reading);
            B("B5_api_active_true", active_true.Reading);
            B("B5_console_active_yes", active_console);

            active_yes.Reading.Rows.Should().Be(active_console.Rows,
                "the API filter and the console must agree on active=yes — the panel's active-connection reads stand on it");

            // B6: the date literal — the API keeps the ISO `s` literal, the console needs a quoted one (Docs/27 F1)
            List<SessionModel> ordered = [.. b2.Last.Where(session => !string.IsNullOrEmpty(session.Ended)).OrderBy(session => session.Ended, StringComparer.Ordinal)];
            var earliest = DateTime.ParseExact(ordered[0].Ended!, RouterOsTimeFormat, CultureInfo.InvariantCulture);
            var watermark = DateTime.ParseExact(ordered[rows / 4].Ended!, RouterOsTimeFormat, CultureInfo.InvariantCulture);
            var fallback = watermark == earliest;

            if (fallback) watermark = watermark.AddSeconds(-1);

            var literal = watermark.ToString("s", CultureInfo.InvariantCulture);
            var quoted = watermark.ToString(RouterOsTimeFormat, CultureInfo.InvariantCulture);

            B("watermark",
                $"ended_of_row_{rows / 4}={ordered[rows / 4].Ended} one_second_earlier={fallback} api_literal={literal} console_literal={quoted}");

            foreach (var field in new[] { nameof(SessionModel.Ended), nameof(SessionModel.Started) })
            {
                // the console knows the field by its RouterOS name, the API filter by the model property
                var routeros_field = TikParam.GetFieldName<SessionModel>(field);

                // what a working comparison must select, counted here from the unfiltered read
                var expected = b2.Last.Count(session => string.CompareOrdinal(Field(session, field), quoted) > 0);
                var api_rows = await MedianAsync(() => ReadAsync(api, TikParam.Greater<SessionModel>(field, literal)));
                var console_quoted = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only where {routeros_field}>\"{quoted}\"");
                var console_plain = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only where {routeros_field}>{literal}");
                var console_totime = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only where {routeros_field}>[:totime \"{quoted}\"]");

                // the console's quoted literal is the reference a time comparison must meet; what the API literal
                // selects differs between RouterOS versions (Docs/27 §9), so it is recorded, not asserted
                console_quoted.Rows.Should().Be(expected,
                    $"the console's quoted literal must select the rows after the watermark for {routeros_field}");

                B($"B6_{field}",
                    $"expected_after_watermark={expected} api_gt_literal={api_rows.Reading} console_quoted={console_quoted} " +
                    $"console_plain={console_plain} console_totime={console_totime} rows_total={total.Rows} " +
                    $"api_literal_selects={(api_rows.Reading.Rows == expected ? "the same rows" : api_rows.Reading.Rows == 0 ? "nothing" : "other rows")}");
            }

            // 4. the cleanup rehearsal (Docs/27 §6 step 1). The cutoff is typed: `get date` alone is a string on
            //    7.20.6 and a time field never compares to a string; a day is added to it to mean "everything planted".
            var monitored = users[^1];
            var before = await MonitorOnceAsync(admin, monitored);

            B("cleanup_totals_before", before);

            await CleanupRehearsalAsync(scope, handler, admin, CleanupScriptName + "-raw-date", CleanupBody("[/system clock get date]"), expected: 0);
            await CleanupRehearsalAsync(scope, handler, admin, CleanupScriptName, CleanupBody("([/system clock get date] + 1d)"), total.Rows - OpenRows);

            var after = await MonitorOnceAsync(admin, monitored);

            B("cleanup_totals_after", after);

            after.Should().Be(before, "removing closed sessions must not change what a user's monitor reports (Docs/27 F2)");

            var remaining = await ConsoleCountAsync(admin, $"{SessionMenu} print count-only");

            remaining.Rows.Should().Be(OpenRows, "the cleanup removes the closed rows and leaves the open ones");

            // the real expression: nothing is older than two days, so nothing goes
            await CleanupRehearsalAsync(scope, handler, admin, CleanupScriptName + "-2d", CleanupBody("([/system clock get date] - 2d)"), expected: 0);

            (await ConsoleCountAsync(admin, $"{SessionMenu} print count-only")).Rows.Should().Be(OpenRows);

            // 5. the K-row table: what the cleanup buys on every read
            B("B7_console_count_user", Scan(await ConsoleCountAsync(admin, $"{SessionMenu} print count-only where user=\"{one}\""), baseline, OpenRows));
            B("B7_api_unfiltered", (await MedianAsync(() => ReadAsync(api))).Reading);
            B("B7_api_user", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Username), one)))).Reading);
            B("B7_api_user_active_yes", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Username), one), Equal(nameof(SessionModel.Active), "yes")))).Reading);
            B("B7_api_active_yes", (await MedianAsync(() => ReadAsync(api, Equal(nameof(SessionModel.Active), "yes")))).Reading);
        }
        finally
        {
            leftovers = await FakeNasProbe.CleanupAsync(VmKey, scope, router, sessions, users, B);

            try
            {
                await TestVmAdmin.Run(VmKey, $"{ScriptMenu} remove [find where name~{FakeNasProbe.ConsoleRegex(CleanupScriptName)}]");
            }
            catch (Exception error)
            {
                B("cleanup_remove_scripts", $"FAILED: {error.Message}");
            }
        }

        leftovers.Should().Be((0, 0, 0), "the probe must leave the router as it found it");
    }

    // The sessions of the fake NAS, the router entry and the user — in that order, while the sessions still
    // carry the user's name: once the user is gone they only hold an internal reference no filter finds.
    private async Task RemoveUserAsync(IServiceScope scope, ServerEntity router, string username)
    {
        var nas = FakeNasRouter.NasAddress(VmKey);

        try
        {
            await TestVmAdmin.Run(VmKey, $"{SessionMenu} remove [find where nas-ip-address={nas}]");
            await FakeNasRouter.RemoveAsync(VmKey);
            await FakeNasRouter.RemoveUsersAsync(scope, router, [username]);

            A("cleanup", $"sessions={await FakeNasProbe.CountAsync(VmKey, $"{SessionMenu} print count-only where nas-ip-address={nas}")} " +
                         $"users={await FakeNasProbe.CountAsync(VmKey, $"{UserMenu} print count-only where name={username}")}");
        }
        catch (Exception error)
        {
            A("cleanup", $"FAILED: {error.Message}");
        }
    }

    /// <summary>Sends the Start to every endpoint until one answers; null when none did.</summary>
    private async Task<IPEndPoint?> StartAsync(
        FakeNas fake, IPEndPoint[] endpoints, string username, string session_id, NasAccounting counters, string step)
    {
        foreach (var endpoint in endpoints)
        {
            var reply = await fake.AccountingAsync(endpoint, AcctStatus.Start, username, session_id, counters);

            A($"{step}_port_{endpoint.Port}", Describe(reply));

            if (reply != null) return endpoint;
        }

        return null;
    }

    // Creates the cleanup script with the admin API (the body keeps its lines), runs it from the console,
    // reads its log line back and removes it.
    private async Task CleanupRehearsalAsync(
        IServiceScope scope, ITik4NetHandler handler, ISshCommandChannel admin, string name, string body, int expected)
    {
        using (var direct = await handler.ConnectTo(TestVmTunnel.DirectServer(VmKey, TestVmTunnel.MikrotikServerId + 2, ServerFeature.Radius)))
        {
            direct.CreateCommand($"{ScriptMenu}/add",
                    new TikParam("name", name) { ParameterFormat = TikCommandParameterFormat.NameValue },
                    new TikParam("policy", "read,write,policy,test") { ParameterFormat = TikCommandParameterFormat.NameValue },
                    new TikParam("source", body) { ParameterFormat = TikCommandParameterFormat.NameValue })
                .ExecuteNonQuery();
        }

        var watch = Stopwatch.StartNew();
        var run = await Task.Run(() => admin.Execute($"{ScriptMenu} run {name}", LongCommand));

        EnsureSuccess(run, $"run the cleanup script {name}");

        // the log keeps the earlier rehearsal's line too: the newest run's is the last one
        var line = (await RunAsync(admin, $"{LogMenu} print without-paging where message~\"{CleanupScriptName}\""))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[^1];

        await RunAsync(admin, $"{ScriptMenu} remove [find where name={name}]");

        B($"{name}_log", line);
        B($"{name}_run_ms", $"{watch.Elapsed.TotalMilliseconds:F0}");

        Regex.Match(line, $@"removed (\d+) closed sessions").Groups[1].Value.Should().Be(expected.ToString(),
            $"the cleanup script must report the closed rows it removed: {line}");
    }

    // Docs/27 §6 step 1 as drafted, with the cutoff as given and the duration of each step in the log line
    private static string CleanupBody(string cutoff) => $$"""
        :local cutoff {{cutoff}}
        :local before [/user-manager/session print count-only where active=no && ended < $cutoff]
        :local t0 [:timestamp]
        /user-manager/session remove [find where active=no && ended < $cutoff]
        :local t1 [:timestamp]
        /user-manager/database/optimize-db
        :local t2 [:timestamp]
        :log warning ("um-session-cleanup-probe: removed " . $before . " closed sessions ended before " . $cutoff . " remove=" . ($t1 - $t0) . " optimize-db=" . ($t2 - $t1))
        """;

    // The user's totals as `monitor once` prints them: what the cleanup must not change
    private async Task<string> MonitorOnceAsync(ISshCommandChannel admin, string username)
    {
        var printed = await RunAsync(admin, $"{UserMenu} print where name={username}");
        var number = RowNumberPattern.Match(printed).Groups[1].Value;

        number.Should().NotBeEmpty($"user {username} must be listed before it can be monitored: {printed}");

        return Regex.Replace(await RunAsync(admin, $"{UserMenu} monitor {number} once"), @"\s+", " ").Trim();
    }

    private async Task<(Reading Reading, List<SessionModel> Last)> MedianAsync(
        Func<Task<List<SessionModel>>> read, int repeat = 3)
    {
        var samples = new List<double>();
        List<SessionModel> last = [];

        for (var index = 0; index < repeat; index++)
        {
            var watch = Stopwatch.StartNew();

            last = await read();
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }

        return (new Reading(last.Count, Median(samples)), last);
    }

    private static Task<List<SessionModel>> ReadAsync(ITikConnection connection, params ITikCommandParameter[] filters) =>
        Task.Run(() => connection.LoadList<SessionModel>(filters).ToList());

    private async Task<double> MedianMsAsync(Func<Task> action, int repeat = 3)
    {
        var samples = new List<double>();

        for (var index = 0; index < repeat; index++)
        {
            var watch = Stopwatch.StartNew();

            await action();
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }

        return Median(samples);
    }

    private async Task<Counting> ConsoleCountAsync(ISshCommandChannel admin, string command, int repeat = 3)
    {
        var output = string.Empty;

        var median = await MedianMsAsync(async () => output = await RunAsync(admin, command), repeat);

        return new Counting(FakeNasRouter.CountOnly(output), median);
    }

    // One console command over an open admin session; a RouterOS error text is a failure, like everywhere else in the fixtures
    private static async Task<string> RunAsync(ISshCommandChannel admin, string command)
    {
        var result = await Task.Run(() => admin.Execute(command, LongCommand));

        EnsureSuccess(result, command);

        return result.Output.Replace("\r", string.Empty);
    }

    private static void EnsureSuccess(SshCommandResult result, string what)
    {
        var verdict = CommandOutcome.Classify(result, OperatingSystem.Mikrotik);

        verdict.Success.Should().BeTrue($"the console command must succeed: {what}{Environment.NewLine}{verdict.Result}");
    }

    private static async Task<string> ConsoleAsync(string command) =>
        (await TestVmAdmin.Run(VmKey, command)).Output.Replace("\r", string.Empty);

    private static TikParam Equal(string field, string value) => TikParam.Equal<SessionModel>(field, value);

    private static string? Field(SessionModel session, string field) => field == nameof(SessionModel.Ended) ? session.Ended : session.Started;

    private static string Scan(Counting counting, double baseline, int rows) =>
        $"{counting} minus_baseline_ms={counting.Milliseconds - baseline:F0} scan_us_per_row={(counting.Milliseconds - baseline) * 1000 / rows:F1}";

    private static double Median(List<double> samples) => samples.Order().ElementAt(samples.Count / 2);

    private void Record(string step, IEnumerable<SessionModel> sessions)
    {
        foreach (var session in sessions)
        {
            A(step, $"active={session.Active} nas-ip-address={session.NasIpAddress} acct-session-id={session.SessionId} " +
                    $"started={session.Started} ended={session.Ended ?? "none"} download={session.Download} upload={session.Upload}");
        }
    }

    private void A(string key, object value) => output.WriteLine($"{ProbeA} | {key}={OneLine($"{value}")}");

    private void B(string key, object value) => output.WriteLine($"{ProbeB} | {key}={OneLine($"{value}")}");

    private static string Describe(RadiusReply? reply) =>
        reply == null
            ? "no-reply"
            : $"code={reply.Code} from={reply.Address}:{reply.Port} rtt_ms={reply.RoundTrip.TotalMilliseconds:F1} " +
              $"authenticator={(reply.AuthenticatorValid ? "valid" : "INVALID")} " +
              $"message-authenticator={(reply.MessageAuthenticatorValid switch { null => "absent", true => "valid", false => "INVALID" })}";

    private static string OneLine(string text) =>
        Regex.Replace(text, @"\s*\n\s*", " || ").Trim();

    private sealed record Reading(int Rows, double Milliseconds)
    {
        public double MicrosecondsPerRow => Rows > 0 ? Milliseconds * 1000 / Rows : 0;

        public override string ToString() => $"rows={Rows} ms={Milliseconds:F0} us_per_row={MicrosecondsPerRow:F1}";
    }

    private sealed record Counting(int Rows, double Milliseconds)
    {
        public override string ToString() => $"rows={Rows} ms={Milliseconds:F0}";
    }
}
