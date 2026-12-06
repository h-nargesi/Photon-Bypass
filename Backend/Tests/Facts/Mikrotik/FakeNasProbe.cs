using System.Diagnostics;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.Mikrotik;

/// <summary>
/// What the two session probes (Docs/27 §9) share: the router entry, the users and
/// the planted closed rows — sized by a calibration read so that one unfiltered read
/// through the tunnel lasts about the target — and the cleanup that hands the router
/// back as it was.
/// </summary>
internal static class FakeNasProbe
{
    public const string SessionMenu = "/user-manager/session";

    public const string UserMenu = "/user-manager/user";

    /// <summary>Users the planted rows are spread over.</summary>
    public const int UserCount = 20;

    public const int CalibrationRows = 1_000;

    public const int MinimumRows = 10_000;

    public const int MaximumRows = 30_000;

    public static readonly TimeSpan TargetRead = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A planted session table is removed with one RouterOS <c>remove [find]</c>.
    /// The panel command timeout is 30s; after the probe's own full-table scans
    /// that remove outlasts it, and cancelling the command leaves rows behind.
    /// The session probe already budgets ten minutes for this class of command.
    /// </summary>
    public static readonly TimeSpan SessionRemoveTimeout = TimeSpan.FromMinutes(10);

    /// <summary>A planted table: the rows it holds and what the seeding cost.</summary>
    public sealed record Planted(int Rows, FakeNasSessions.Report Calibration, FakeNasSessions.Report Rest, double CalibrationReadMilliseconds);

    /// <summary>
    /// Adds the router entry, creates the users through the panel path and plants
    /// closed rows: <see cref="CalibrationRows"/> first, then as many more as a read
    /// of <see cref="TargetRead"/> needs at the rate the calibration read measured.
    /// </summary>
    public static async Task<Planted> PlantAsync(
        string vmKey, IServiceScope scope, ServerEntity router, IReadOnlyList<string> users, FakeNasSessions sessions,
        Func<Task<int>> calibrationRead, Action<string, object> line)
    {
        await FakeNasRouter.AddAsync(vmKey, FakeNasRouter.NasAddress(vmKey));

        foreach (var user in users) await FakeNasRouter.CreateUserAsync(scope, router, user);

        var calibration = await sessions.AddClosedAsync(CalibrationRows);

        line("seed_calibration", Seed(sessions, calibration));

        var watch = Stopwatch.StartNew();
        var calibration_rows = await calibrationRead();
        var calibration_milliseconds = watch.Elapsed.TotalMilliseconds;

        calibration_rows.Should().Be(CalibrationRows, "the calibration read must see the calibration rows");

        var seconds_per_row = calibration_milliseconds / 1000 / CalibrationRows;
        var rows = (int)Math.Clamp(Math.Ceiling(TargetRead.TotalSeconds / seconds_per_row), MinimumRows, MaximumRows);

        line("rows_target",
            $"calibration_rows={calibration_rows} calibration_ms={calibration_milliseconds:F0} ms_per_row={seconds_per_row * 1000:F3} " +
            $"target_ms={TargetRead.TotalMilliseconds:F0} rows={rows}");

        var rest = await sessions.AddClosedAsync(rows - CalibrationRows);

        line("seed_rest", Seed(sessions, rest));

        return new Planted(rows, calibration, rest, calibration_milliseconds);
    }

    /// <summary>
    /// Stops the open rows, removes the sessions, the router entry and the users, and
    /// counts what stayed behind. The sessions go by their NAS address, which they keep
    /// whatever happens to their user. Every step runs even when an earlier one failed:
    /// a leftover of one probe leaks into the next test of the run.
    /// </summary>
    public static async Task<(int Sessions, int Users, int Routers)> CleanupAsync(
        string vmKey, IServiceScope scope, ServerEntity router, FakeNasSessions sessions, IReadOnlyList<string> users,
        Action<string, object> line)
    {
        var nas = FakeNasRouter.NasAddress(vmKey);
        var users_regex = ConsoleRegex(FakeNasRouter.UserPrefix);

        await GuardAsync("stop_open_rows", () => sessions.StopOpenAsync(), line);
        await GuardAsync("remove_sessions", () => TestVmAdmin.Run(
            vmKey, $"{SessionMenu} remove [find where nas-ip-address={nas}]", SessionRemoveTimeout), line);
        await GuardAsync("remove_router_entry", () => FakeNasRouter.RemoveAsync(vmKey), line);
        await GuardAsync("remove_users", () => FakeNasRouter.RemoveUsersAsync(scope, router, users), line);

        var leftover_sessions = await CountAsync(vmKey, $"{SessionMenu} print count-only where nas-ip-address={nas}");
        var leftover_users = await CountAsync(vmKey, $"{UserMenu} print count-only where name~{users_regex}");
        var leftover_routers = await CountAsync(vmKey, "/user-manager router print count-only");

        line("cleanup_leftovers", $"sessions={leftover_sessions} users={leftover_users} routers={leftover_routers}");

        return (leftover_sessions, leftover_users, leftover_routers);
    }

    public static string Seed(FakeNasSessions sessions, FakeNasSessions.Report report) =>
        $"packets={report.Packets} answered={report.Answered} unanswered={report.Unanswered} ms={report.Elapsed.TotalMilliseconds:F0} " +
        $"packets_per_s={report.PacketsPerSecond:F0} radius_port={sessions.Radius.Port} answers={sessions.Answers}";

    // a regex for a RouterOS console filter that matches names starting with the text: anchored, escaped for
    // the regex, then quoted with its backslashes doubled — `"^it\\.nas\\."` for `it.nas.`
    public static string ConsoleRegex(string text) => $"\"^{Regex.Escape(text).Replace(@"\", @"\\")}\"";

    /// <summary>The number of rows a console <c>print count-only</c> reports; -1 when the router could not be asked.</summary>
    public static async Task<int> CountAsync(string vmKey, string command)
    {
        try
        {
            return FakeNasRouter.CountOnly((await TestVmAdmin.Run(vmKey, command)).Output);
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static async Task GuardAsync(string step, Func<Task> action, Action<string, object> line)
    {
        try
        {
            await action();

            line($"cleanup_{step}", "ok");
        }
        catch (Exception error)
        {
            line($"cleanup_{step}", $"FAILED: {error.Message}");
        }
    }
}
