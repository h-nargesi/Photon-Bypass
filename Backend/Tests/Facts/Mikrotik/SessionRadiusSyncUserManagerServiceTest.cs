using FluentAssertions;
using Moq;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Mikrotik.Radius.Application;
using PhotonBypass.ServerBridge;
using PhotonBypass.ServerBridge.Services;
using tik4net;
using tik4net.Objects;

namespace PhotonBypass.Test.Facts.Mikrotik;

/// <summary>
/// The session sync shares the per-server API token with account sync, so a
/// dashboard read cannot open a second User Manager connection while the
/// hourly traffic read still holds the first one.
/// </summary>
public class SessionRadiusSyncUserManagerServiceTest
{
    [Fact]
    public async Task GetActiveConnections_SameServer_WaitsUntilTheFirstReadFinishes()
    {
        var gate = new BlockingApi();
        var service = new SessionRadiusSyncUserManagerService(gate.Handler, new ResourceSynchronization());
        var server = new ServerEntity { Id = 1, Name = "VM04" };

        var first = service.GetActiveConnections(server, "shahrokhm");
        await gate.Reading.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var second = service.GetActiveConnections(server, "shahrokhm");
        await Task.Delay(150);

        gate.Opens.Should().Be(1, "the second read must not open the API while the first connection is still reading");
        second.IsCompleted.Should().BeFalse();

        gate.Release.SetResult();

        (await first.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeEmpty();
        (await second.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeEmpty();
        gate.Opens.Should().Be(2);
    }

    [Fact]
    public async Task GetTrafficData_DifferentServers_OpenTogether()
    {
        var gate = new BlockingApi();
        var service = new SessionRadiusSyncUserManagerService(gate.Handler, new ResourceSynchronization());

        var first = service.GetTrafficData(new ServerEntity { Id = 1, Name = "VM04" }, null);
        var second = service.GetTrafficData(new ServerEntity { Id = 2, Name = "VM05" }, null);

        await Task.WhenAll(gate.Reading.Task, gate.SecondReading.Task).WaitAsync(TimeSpan.FromSeconds(5));

        gate.Opens.Should().Be(2);

        gate.Release.SetResult();

        (await first.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeEmpty();
        (await second.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeEmpty();
    }

    [Theory]
    [InlineData("1h45m", 105)]
    [InlineData("0s", 0)]
    public void RouterOsUptime_ParsesTheSessionClock(string raw, int minutes)
    {
        TikTimeHelper.FromTikTimeToTimeSpan(raw).TotalMinutes.Should().Be(minutes);
    }

    /// <summary>An API double whose read blocks until <see cref="Release"/>.</summary>
    private sealed class BlockingApi
    {
        private int opens;

        public BlockingApi()
        {
            var mock = new Mock<ITik4NetHandler>();

            // Yield so the service's synchronous API read blocks a pool thread, not the test thread.
            mock.Setup(handler => handler.ConnectTo(It.IsAny<ServerEntity>()))
                .Returns(async () =>
                {
                    await Task.Yield();
                    return Connection();
                });

            Handler = mock.Object;
        }

        public ITik4NetHandler Handler { get; }

        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource SecondReading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Opens => Volatile.Read(ref opens);

        private ITikConnection Connection()
        {
            var which = Interlocked.Increment(ref opens);

            var command = new Mock<ITikCommand>();
            command.SetupGet(item => item.Parameters).Returns(new List<ITikCommandParameter>());
            command.Setup(item => item.ExecuteList()).Returns(() =>
            {
                (which == 1 ? Reading : SecondReading).TrySetResult();
                Release.Task.GetAwaiter().GetResult();
                return [];
            });

            var connection = new Mock<ITikConnection>();
            connection.Setup(item => item.CreateCommand(
                    It.IsAny<string>(),
                    It.IsAny<TikCommandParameterFormat>(),
                    It.IsAny<ITikCommandParameter[]>()))
                .Returns(command.Object);

            return connection.Object;
        }
    }
}
