using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using PhotonBypass.ServerBridge.Tunnel;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using Renci.SshNet;
using Renci.SshNet.Common;
using tik4net;
using tik4net.Objects;
using tik4net.Objects.System;
using Xunit.Abstractions;

namespace PhotonBypass.Test.Facts.Mikrotik;

/// <summary>
/// What a second API connection does to one that is reading the whole session
/// table over the SSH tunnel (Docs/27 §1, §10): on the pooled forward (C1), on a
/// second forward of the same raw SSH.NET session (C2), on a second session (C3)
/// and through OpenSSH (C4), against an idle first connection (C0). A probe
/// records: C0 is the only variant that must work. Every line it prints starts
/// with <c>PROBE-C</c>, so the numbers can be copied into Docs/25 and Docs/27.
/// </summary>
[Collection(MikrotikBaseTestCollection.Name)]
[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public class MikrotikTunnelCapacityProbeTest(ITestOutputHelper output) : OutSourceLevelServiceInitializer
{
    private const string VmKey = "Mikrotik-Base";

    private const string Probe = "PROBE-C";

    private const int ApiPort = 8728;

    /// <summary>Long enough to tell a connection that waits for the first read from one that will never answer.</summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(60);

    private static ServerEntity Router() => TestVmTunnel.Server(VmKey, TestVmTunnel.MikrotikServerId, ServerFeature.Radius);

    /// <summary>One unfiltered read of the table: the rows it returned and how long it took.</summary>
    private sealed record BulkRead(int Rows, double Milliseconds);

    /// <summary>The second connection's attempt to log in and read the identity while the first is busy.</summary>
    private sealed record Second(bool Answered, double OpenMilliseconds, double ReplyMilliseconds, bool DuringRead, string? Identity, string? Error)
    {
        public override string ToString() =>
            $"answered={Answered} open_ms={OpenMilliseconds:F0} reply_ms={ReplyMilliseconds:F0} answered_during_read={DuringRead}" +
            (Identity == null ? string.Empty : $" identity={Identity}") +
            (Error == null ? string.Empty : $" error={Error}");
    }

    [Fact(Skip = "Too long")]
    public async Task Tunnel_SecondApiConnectionDuringABulkRead_IsMeasured()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(VmKey, this);

        var router = Router();
        var pool = scope.ServiceProvider.GetRequiredService<ISshTunnelPool>();
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();
        var credentials = TestVmTunnel.ServiceAddress(VmKey, ServerFeature.UserManager);
        var username = credentials.Username ?? throw new InvalidOperationException("The tunnel API user of the router test VM is not configured.");
        var password = credentials.Password ?? throw new InvalidOperationException("The tunnel API password of the router test VM is not configured.");
        string[] users = [.. Enumerable.Range(0, FakeNasProbe.UserCount).Select(_ => FakeNasRouter.NewUsername())];
        var sessions = new FakeNasSessions(FakeNasRouter.NasAddress(VmKey), FakeNasRouter.SharedSecret, FakeNasRouter.RadiusEndpoints(VmKey), users);
        (int Sessions, int Users, int Routers) leftovers = (-1, -1, -1);

        // read again for every variant: a dropped pooled session is replaced by one with another forward port
        async Task<int> PooledPortAsync() => (await pool.GetAsync(router)).ForwardedPort(ApiPort);

        try
        {
            C("routeros", (await TestVmAdmin.Run(VmKey, ":put [/system/resource/get version]")).Output.Trim());

            FakeNasProbe.Planted planted;

            using (var calibration = await handler.ConnectTo(router))
            {
                planted = await FakeNasProbe.PlantAsync(VmKey, scope, router, users, sessions,
                    () => Task.Run(() => calibration.LoadList<SessionModel>().ToList().Count), C);
            }

            C("planted_rows", planted.Rows);

            // C0 control: the first connection idles, the second must get through
            using (var idle = await OpenAsync(await PooledPortAsync(), username, password))
            {
                var control = await SecondAsync(await PooledPortAsync(), idle_read: null, username, password);

                C("C0_same_forward_idle_a", $"a=idle b={control}");

                control.Answered.Should().BeTrue("a second API connection next to an idle one is the baseline the tunnel must meet");
            }

            await HealthAsync("C0", handler, pool, router);

            // C1: the shape of Docs/27 §1 — both connections through the pooled forward, B right after A starts
            // and again ten seconds into the read: a stall that builds up would only show later in the read
            await VariantAsync("C1_same_forward", await PooledPortAsync(), await PooledPortAsync(), username, password);
            await VariantAsync("C1b_same_forward_b_after_10s", await PooledPortAsync(), await PooledPortAsync(), username, password, TimeSpan.FromSeconds(10));
            await HealthAsync("C1", handler, pool, router);

            // C2: two forwards on one raw SSH.NET session
            using (var raw = await RawForwards.OpenAsync())
            {
                await VariantAsync("C2_two_forwards_one_session", raw.First, raw.Second, username, password);
                await VariantAsync("C2b_both_on_first_forward", raw.First, raw.First, username, password);
            }

            await HealthAsync("C2", handler, pool, router);

            // C3: the second connection over its own SSH session
            var other = TestVmTunnel.Server(VmKey, TestVmTunnel.MikrotikServerId + 1, ServerFeature.Radius);
            var other_session = await pool.GetAsync(other);

            await VariantAsync("C3_second_ssh_session", await PooledPortAsync(), other_session.ForwardedPort(ApiPort), username, password);

            pool.Fault(other.Id, other_session.Generation, "probe cleanup");

            await HealthAsync("C3", handler, pool, router);

            // C4: OpenSSH — the same forwards with another client, which isolates the agent
            using (var first = await OpenSshTunnel.StartAsync(2))
            {
                await VariantAsync("C4a_openssh_same_forward", first.Ports[0], first.Ports[0], username, password);
                await VariantAsync("C4b_openssh_two_forwards_one_session", first.Ports[0], first.Ports[1], username, password);
            }

            using (var first = await OpenSshTunnel.StartAsync(1))
            using (var second = await OpenSshTunnel.StartAsync(1))
            {
                await VariantAsync("C4c_openssh_two_sessions", first.Ports[0], second.Ports[0], username, password);
            }

            await HealthAsync("C4", handler, pool, router);
        }
        finally
        {
            leftovers = await FakeNasProbe.CleanupAsync(VmKey, scope, router, sessions, users, C);
        }

        leftovers.Should().Be((0, 0, 0), "the probe must leave the router as it found it");
    }

    /// <summary>
    /// A logs in on <paramref name="portA"/> and reads the whole table on a worker thread; once it is
    /// reading — and <paramref name="delay"/> has passed — B logs in on <paramref name="portB"/> and
    /// reads the identity. Nothing gives up on A.
    /// </summary>
    private async Task VariantAsync(
        string name, int portA, int portB, string username, string password, TimeSpan? delay = null)
    {
        ITikConnection? opened = null;

        try
        {
            var first = opened = await OpenAsync(portA, username, password);

            var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            first.OnReadRow += (_, _) => reading.TrySetResult();

            var watch = Stopwatch.StartNew();
            var bulk = Task.Run(() => new BulkRead(first.LoadList<SessionModel>().ToList().Count, watch.Elapsed.TotalMilliseconds));

            await reading.Task.WaitAsync(ProbeTimeout);

            if (delay is { } later) await Task.Delay(later);

            var started = watch.Elapsed;
            var second = await SecondAsync(portB, bulk, username, password);

            C(name, $"b_started_at_ms={started.TotalMilliseconds:F0} a={await OutcomeAsync(bulk)} b={second}");
        }
        catch (Exception error)
        {
            C(name, $"a=failed:{Describe(error)}");
        }
        finally
        {
            DisposeInBackground(opened);
        }
    }

    private async Task<Second> SecondAsync(int port, Task<BulkRead>? idle_read, string username, string password)
    {
        var watch = Stopwatch.StartNew();

        try
        {
            var connection = await OpenAsync(port, username, password);
            var open = watch.Elapsed;

            try
            {
                var identity = await Task.Run(() => connection.LoadList<SystemIdentity>().Single().Name);

                return new Second(true, open.TotalMilliseconds, watch.Elapsed.TotalMilliseconds, idle_read?.IsCompleted == false, identity, null);
            }
            finally
            {
                DisposeInBackground(connection);
            }
        }
        catch (Exception error)
        {
            return new Second(false, watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds, idle_read?.IsCompleted == false, null, Describe(error));
        }
    }

    private static async Task<string> OutcomeAsync(Task<BulkRead> bulk)
    {
        try
        {
            var read = await bulk.WaitAsync(ProbeTimeout);

            return $"rows={read.Rows} ms={read.Milliseconds:F0}";
        }
        catch (Exception error)
        {
            return $"failed:{Describe(error)}";
        }
    }

    // The pooled session is used again by the next variant: a fresh panel-path connection must get through,
    // or the session it went through is dropped so the pool builds a new one
    private async Task HealthAsync(string variant, ITik4NetHandler handler, ISshTunnelPool pool, ServerEntity router)
    {
        var generation = (await pool.GetAsync(router)).Generation;
        var watch = Stopwatch.StartNew();

        try
        {
            using var connection = await handler.ConnectTo(router);
            var identity = connection.LoadList<SystemIdentity>().Single().Name;

            C($"{variant}_health", $"ok ms={watch.Elapsed.TotalMilliseconds:F0} identity={identity}");
        }
        catch (Exception error)
        {
            C($"{variant}_health", $"FAILED ms={watch.Elapsed.TotalMilliseconds:F0}: {Describe(error)}");

            pool.Fault(router.Id, generation, "probe: wedged");
        }
    }

    // A raw tik4net connection to a loopback port: the panel's API user, a bounded open, no pool in between
    private static async Task<ITikConnection> OpenAsync(int port, string username, string password)
    {
        var connection = ConnectionFactory.CreateConnection(TikConnectionType.Api);

        try
        {
            await TikConnectionOpener.OpenAsync(connection, TestVmTunnel.LoopbackAddress, port, username, password, ProbeTimeout);

            return connection;
        }
        catch
        {
            DisposeInBackground(connection);

            throw;
        }
    }

    // A connection that never finished its login is closed on a worker: disposing a stalled one can block forever
    private static void DisposeInBackground(ITikConnection? connection)
    {
        if (connection == null) return;

        _ = Task.Run(() =>
        {
            try
            {
                connection.Dispose();
            }
            catch (Exception)
            {
                // a stalled connection is dropped with its socket; nothing is left to report
            }
        });
    }

    private static string Describe(Exception error) => $"{error.GetType().Name}: {error.Message}";

    private void C(string key, object value) => output.WriteLine($"{Probe} | {key}={value}");

    /// <summary>Two loopback forwards to the API port over one raw SSH.NET session with the tunnel key and the recorded pin.</summary>
    private sealed class RawForwards : IDisposable
    {
        private const int Forwards = 2;

        private readonly SshClient client;

        private readonly List<ForwardedPortLocal> forwards = [];

        private RawForwards(SshClient client) => this.client = client;

        public int First => (int)forwards[0].BoundPort;

        public int Second => (int)forwards[1].BoundPort;

        public static async Task<RawForwards> OpenAsync()
        {
            var vm = TestVmOptions.Get(VmKey);
            var user = vm.TunnelUser ?? throw new InvalidOperationException($"TunnelUser of test VM '{VmKey}' is not configured.");
            var pin = TestVmTunnel.Pin(VmKey);

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(TestVmTunnel.TunnelKey(VmKey)));

            var client = new SshClient(new ConnectionInfo(vm.Ip, vm.SshPort, user, new PrivateKeyAuthenticationMethod(user, new PrivateKeyFile(stream)))
            {
                Timeout = TimeSpan.FromSeconds(15),
            })
            {
                KeepAliveInterval = TimeSpan.FromSeconds(30),
            };

            client.HostKeyReceived += (_, key) => key.CanTrust = string.Equals(pin, "SHA256:" + key.FingerPrintSHA256, StringComparison.Ordinal);

            var forwards = new RawForwards(client);

            try
            {
                await client.ConnectAsync(CancellationToken.None);

                for (var index = 0; index < Forwards; index++)
                {
                    var forward = new ForwardedPortLocal(TestVmTunnel.LoopbackAddress, 0, TestVmTunnel.LoopbackAddress, (uint)ApiPort);

                    client.AddForwardedPort(forward);
                    forward.Start();
                    forwards.forwards.Add(forward);
                }

                return forwards;
            }
            catch
            {
                forwards.Dispose();

                throw;
            }
        }

        public void Dispose()
        {
            foreach (var forward in forwards)
            {
                try
                {
                    if (forward.IsStarted) forward.Stop();
                }
                catch (Exception)
                {
                    // the session is closed below whatever a forward still does
                }

                client.RemoveForwardedPort(forward);
            }

            forwards.Clear();

            try
            {
                client.Disconnect();
            }
            catch (Exception)
            {
                // a session that already went is as closed as it needs to be
            }

            client.Dispose();
        }
    }

    /// <summary>
    /// An OpenSSH client holding loopback forwards to the API port, with the tunnel key and the
    /// option set of <c>verify_tunnel_fixture</c> in Scripts/mikrotik-test-vms.sh. Missing <c>ssh</c>
    /// fails the probe: this variant has no substitute.
    /// </summary>
    private sealed class OpenSshTunnel : IDisposable
    {
        private const string Executable = "ssh";

        private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(30);

        private readonly Process process;

        private readonly Task<string> errors;

        private OpenSshTunnel(Process process, int[] ports)
        {
            this.process = process;
            Ports = ports;
            errors = ReadAsync(process.StandardError);
        }

        public int[] Ports { get; }

        public static async Task<OpenSshTunnel> StartAsync(int forwards)
        {
            var vm = TestVmOptions.Get(VmKey);
            var user = vm.TunnelUser ?? throw new InvalidOperationException($"TunnelUser of test VM '{VmKey}' is not configured.");
            var key = TestVmOptions.ResolveFile(vm.TunnelKeyFile ?? throw NoKey());
            var ports = Enumerable.Range(0, forwards).Select(_ => FreeLoopbackPort()).ToArray();

            var start = new ProcessStartInfo(Executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
            };

            foreach (var argument in new[]
                     {
                         "-i", key,
                         "-o", "IdentitiesOnly=yes",
                         "-o", "BatchMode=yes",
                         "-o", "StrictHostKeyChecking=no",
                         "-o", "UserKnownHostsFile=/dev/null",
                         "-o", "ExitOnForwardFailure=yes",
                         "-o", "ServerAliveInterval=5",
                         "-o", "LogLevel=ERROR",
                         "-N",
                     })
            {
                start.ArgumentList.Add(argument);
            }

            foreach (var port in ports)
            {
                start.ArgumentList.Add("-L");
                start.ArgumentList.Add($"{TestVmTunnel.LoopbackAddress}:{port}:{TestVmTunnel.LoopbackAddress}:{ApiPort}");
            }

            start.ArgumentList.Add($"{user}@{vm.Ip}");

            Process process;

            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException($"{Executable} did not start.");
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or FileNotFoundException)
            {
                throw new InvalidOperationException(
                    $"The OpenSSH client '{Executable}' is required for probe C4 of {nameof(MikrotikTunnelCapacityProbeTest)}: install it or run the probe on a host that has it.",
                    error);
            }

            var tunnel = new OpenSshTunnel(process, ports);

            try
            {
                await tunnel.WaitUntilForwardingAsync();
            }
            catch (Exception error)
            {
                tunnel.Dispose();

                throw new InvalidOperationException($"ssh did not start forwarding: {error.Message} stderr: {await tunnel.errors}", error);
            }

            return tunnel;
        }

        public void Dispose()
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);

                process.WaitForExit(5000);
            }
            catch (Exception)
            {
                // the process is gone or going; the forwards die with it
            }

            process.Dispose();
        }

        // ssh listens on its forwards once it is logged in: a loopback connect that succeeds means it is up
        private async Task WaitUntilForwardingAsync()
        {
            var watch = Stopwatch.StartNew();

            foreach (var port in Ports)
            {
                while (true)
                {
                    try
                    {
                        using var client = new TcpClient();

                        await client.ConnectAsync(IPAddress.Loopback, port);

                        break;
                    }
                    catch (SocketException) when (watch.Elapsed < ReadyTimeout)
                    {
                        if (process.HasExited) throw new InvalidOperationException($"ssh exited with {process.ExitCode}: {await errors}");

                        await Task.Delay(TimeSpan.FromMilliseconds(100));
                    }
                }
            }
        }

        private static async Task<string> ReadAsync(StreamReader reader)
        {
            var text = new StringBuilder();

            while (await reader.ReadLineAsync() is { } line) text.AppendLine(line);

            return text.ToString().Trim();
        }

        private static int FreeLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);

            listener.Start();

            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            listener.Stop();

            return port;
        }

        private static Exception NoKey() =>
            new($"The tunnel key file of test VM '{VmKey}' is not configured — add TunnelKeyFile to its TestVmOptions entry.");
    }
}
