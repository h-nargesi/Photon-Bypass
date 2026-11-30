using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Ssh;
using PhotonBypass.ServerBridge.Tik4net;
using PhotonBypass.ServerBridge.Tunnel;
using tik4net;
using tik4net.Objects;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Test.Initializer;

/// <summary>
/// The router side of the fake NAS fixture (Docs/27 §9): the <c>/user-manager/router</c>
/// entry the router matches the NAS packets against, and the users the packets are
/// sent for — created through the panel's own sync path, like any VPN account.
/// A router carries at most one entry, <see cref="Name"/>, removed with
/// <see cref="RemoveAsync"/>; the users go with <see cref="RemoveUsersAsync"/>.
/// </summary>
internal static class FakeNasRouter
{
    public const string Name = "it-nas";

    /// <summary>A test-only secret, like the other fixtures of the repo.</summary>
    public const string SharedSecret = "it-nas.test.123456";

    public const string UserPrefix = "it.nas.";

    /// <summary>The RADIUS ports in the order they are tried: accounting first, then authentication.</summary>
    public static readonly int[] RadiusPorts = [1813, 1812];

    /// <summary>Hex session ids: the shape the panel's own session-id pattern accepts.</summary>
    private const int SessionIdLength = 12;

    private static readonly TimeSpan SessionVisibility = TimeSpan.FromSeconds(3);

    private static readonly Regex CountOnlyPattern = new(@"^\s*(?:Rows:\s*)?(\d+)\s*$", RegexOptions.Compiled | RegexOptions.Multiline);

    public static IPAddress NasAddress(string vmKey) => IPAddress.Parse(TestVmOptions.NasAddress(vmKey));

    /// <summary>The router's RADIUS endpoints, in the order of <see cref="RadiusPorts"/>.</summary>
    public static IPEndPoint[] RadiusEndpoints(string vmKey) =>
        [.. RadiusPorts.Select(port => new IPEndPoint(IPAddress.Parse(TestVmOptions.Get(vmKey).Ip), port))];

    public static string NewUsername() => $"{UserPrefix}{Guid.NewGuid().ToString("N")[..8]}";

    public static string NewSessionId() => Guid.NewGuid().ToString("N")[..SessionIdLength];

    /// <summary>
    /// Enables the User Manager RADIUS server — it is disabled on the test VM — and adds
    /// the router entry the NAS packets are matched by (address + secret).
    /// </summary>
    public static async Task AddAsync(string vmKey, IPAddress nasAddress, string secret = SharedSecret)
    {
        // RouterOS 7.20.6: name, address, shared-secret, coa-port — the address parameter is not `ip-address`
        var enabled = await TestVmAdmin.Run(vmKey, "/user-manager set enabled=yes");
        var added = await TestVmAdmin.Run(vmKey, $"/user-manager router add name={Name} address={nasAddress} shared-secret={secret}");

        EnsureSuccess(enabled, "enable the User Manager RADIUS server");
        EnsureSuccess(added, $"add the fake NAS router entry {Name}");
    }

    /// <summary>Removes the router entry and disables the RADIUS server again; both are idempotent.</summary>
    public static async Task RemoveAsync(string vmKey)
    {
        await TestVmAdmin.Run(vmKey, $"/user-manager router remove [find name={Name}]");
        await TestVmAdmin.Run(vmKey, "/user-manager set enabled=no");
    }

    public static async Task CreateUserAsync(IServiceScope scope, ServerEntity router, string username)
    {
        var accounts = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);

        await accounts.SyncUserAndActive(
            router,
            new VpnAccountEntity { RealmId = 1, Username = username, VpnPassword = username },
            new RenewalEntity { SimultaneousUser = 1, TrafficLimit = 25 * StaticValues.BytesInGigLong, TimeLimitInDays = 10 });
    }

    public static async Task RemoveUsersAsync(IServiceScope scope, ServerEntity router, IEnumerable<string> usernames)
    {
        var accounts = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);

        await accounts.RemoveUsers(router, [.. usernames]);
    }

    /// <summary>The sessions a filter selects, read over the panel's own path (the tunnel).</summary>
    public static async Task<List<SessionModel>> SessionsAsync(IServiceScope scope, ServerEntity router, params ITikCommandParameter[] filters)
    {
        using var connection = await scope.ServiceProvider.GetRequiredService<ITik4NetHandler>().ConnectTo(router);

        return [.. connection.LoadList<SessionModel>(filters)];
    }

    /// <summary>
    /// The sessions of one user over the panel's path, as soon as they are there: the
    /// answer to an accounting packet may come before its row is visible. Returns what
    /// is there when the wait ends.
    /// </summary>
    public static async Task<List<SessionModel>> WaitForSessionsAsync(
        IServiceScope scope, ServerEntity router, string username, TimeSpan? timeout = null)
    {
        var watch = Stopwatch.StartNew();

        while (true)
        {
            var sessions = await SessionsAsync(scope, router, TikParam.Equal<SessionModel>(nameof(SessionModel.Username), username));

            if (sessions.Count > 0 || watch.Elapsed >= (timeout ?? SessionVisibility)) return sessions;

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }
    }

    /// <summary>
    /// The number of rows a console <c>print count-only</c> reports: <c>Rows: N</c>,
    /// or a bare <c>0</c> when there is nothing to count.
    /// </summary>
    public static int CountOnly(string printed)
    {
        var match = CountOnlyPattern.Match(printed ?? string.Empty);

        return match.Success
            ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)
            : throw new FormatException($"No row count in the count-only output: {printed}");
    }

    private static void EnsureSuccess(SshCommandResult result, string what)
    {
        var verdict = CommandOutcome.Classify(result, OperatingSystem.Mikrotik);

        if (!verdict.Success) throw new Exception($"Could not {what}: {verdict.Result}");
    }
}
