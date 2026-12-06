using PhotonBypass.ServerBridge;
using PhotonBypass.ServerBridge.Tunnel;

namespace PhotonBypass.Test.Initializer;

/// <summary>
/// Out-of-band access to a test VM, for fixture work around the panel code under
/// test: the provisioning user with its key on Xui-Test (sudo without a password),
/// <c>admin</c> with its password on the routers. Returns the raw result of one
/// command; RouterOS stops a <c>;</c>-joined line at its first error, so send it one
/// command per call.
/// </summary>
internal static class TestVmAdmin
{
    private static readonly ServerBridgeOptions Defaults = new();

    public static Task<SshCommandResult> Run(string vmKey, string command, CancellationToken ct = default) =>
        Run(vmKey, command, TimeSpan.FromSeconds(Defaults.SshCommandTimeoutSeconds), ct);

    public static async Task<SshCommandResult> Run(string vmKey, string command, TimeSpan timeout, CancellationToken ct = default)
    {
        using var channel = await Open(vmKey, ct);

        return channel.Execute(command, timeout);
    }

    /// <summary>
    /// A connected command channel for a series of commands that share one session:
    /// the connect stays outside a measurement, and one command may run longer than
    /// the panel's command timeout. One command per call, as with <see cref="Run"/>.
    /// </summary>
    public static async Task<ISshCommandChannel> Open(string vmKey, CancellationToken ct = default)
    {
        var vm = TestVmOptions.Get(vmKey);

        // the VM is a local throw-away: its host key is pinned where the panel code is under test, not here
        var session = await new SshConnector().ConnectAsync(Endpoint(vmKey, vm), ct);

        try
        {
            return new Session(session, await session.OpenCommandChannelAsync(ct));
        }
        catch
        {
            session.Dispose();

            throw;
        }
    }

    private static SshEndpoint Endpoint(string vmKey, TestVmEndpoint vm)
    {
        var by_key = vm.AdminKeyFile != null;

        return new SshEndpoint(
            Host: vm.Ip,
            Port: vm.SshPort,
            Username: by_key ? vm.AdminUser ?? throw NoAdminUser(vmKey) : vm.Username,
            Password: by_key ? null : vm.Password,
            PrivateKey: by_key ? TestVmOptions.ReadFixtureFile(vmKey, vm.AdminKeyFile, "provisioning key") : null,
            PassPhrase: null,
            HostKeySha256: null,
            HostKeyPolicy: HostKeyPolicy.Optional,
            ConnectTimeout: TimeSpan.FromSeconds(Defaults.SshConnectTimeoutSeconds),
            KeepAlive: TimeSpan.FromSeconds(Defaults.SshKeepAliveIntervalSeconds));
    }

    private static Exception NoAdminUser(string vmKey) =>
        new($"The provisioning user of test VM '{vmKey}' is not configured — add AdminUser next to AdminKeyFile in Backend/Tests/appsettings.json.");

    /// <summary>The command channel of one connected session; disposing it closes both.</summary>
    private sealed class Session(ISshChannel session, ISshCommandChannel commands) : ISshCommandChannel
    {
        public string Host => commands.Host;

        public SshCommandResult Execute(string command, TimeSpan timeout) => commands.Execute(command, timeout);

        public void Cancel() => commands.Cancel();

        public void Dispose()
        {
            commands.Dispose();
            session.Dispose();
        }
    }
}
