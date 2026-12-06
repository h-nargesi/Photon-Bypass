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
/// Dashboard and hourly reads share one User Manager token per server.
/// A session close does not take that token.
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

    [Fact]
    public async Task CloseConnection_WhileAReadHoldsTheToken_OpensImmediately()
    {
        var gate = new BlockingApi();
        var service = new SessionRadiusSyncUserManagerService(gate.Handler, new ResourceSynchronization());
        var server = new ServerEntity { Id = 1, Name = "VM04" };

        var read = service.GetActiveConnections(server, "shahrokhm");
        await gate.Reading.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var close = service.CloseConnectionBySessionId(server, server, "abc");
        await gate.SecondReading.Task.WaitAsync(TimeSpan.FromSeconds(5));

        gate.Opens.Should().Be(2, "a session close must not queue behind the read token");
        close.IsCompleted.Should().BeFalse();

        gate.Release.SetResult();

        await read.WaitAsync(TimeSpan.FromSeconds(5));
        await close.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task GetTrafficData_DateFilter_UsesTheSortableApiLiteral()
    {
        var index = new DateTime(2026, 11, 22, 13, 1, 42);
        var parameters = new List<ITikCommandParameter>();
        var service = new SessionRadiusSyncUserManagerService(CapturingHandler(parameters), new ResourceSynchronization());

        await service.GetTrafficData(new ServerEntity { Id = 1, Name = "VM04" }, index);

        parameters.Should().ContainSingle();
        parameters[0].Name.Should().Be(">started");
        parameters[0].Value.Should().Be(index.AddSeconds(-1).ToString("s"));
        parameters[0].Value.Should().Be("2026-11-22T13:01:41");
    }

    [Fact]
    public async Task GetTrafficData_WithoutIndex_SendsNoStartedFilter()
    {
        var parameters = new List<ITikCommandParameter>();
        var service = new SessionRadiusSyncUserManagerService(CapturingHandler(parameters), new ResourceSynchronization());

        await service.GetTrafficData(new ServerEntity { Id = 1, Name = "VM04" }, null);

        parameters.Should().NotContain(parameter => parameter.Name == ">started");
    }

    private static ITik4NetHandler CapturingHandler(List<ITikCommandParameter> parameters)
    {
        var command = new Mock<ITikCommand>();
        command.SetupGet(item => item.Parameters).Returns(parameters);
        command.Setup(item => item.ExecuteList()).Returns([]);

        var connection = new Mock<ITikConnection>();
        connection.Setup(item => item.CreateCommand(
                It.IsAny<string>(),
                It.IsAny<TikCommandParameterFormat>(),
                It.IsAny<ITikCommandParameter[]>()))
            .Returns(command.Object);

        var handler = new Mock<ITik4NetHandler>();
        handler.Setup(item => item.ConnectTo(It.IsAny<ServerEntity>()))
            .ReturnsAsync(connection.Object);

        return handler.Object;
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

            // The service calls LoadList synchronously after ConnectTo. Task.Yield
            // resumes inline on a thread-pool thread here, so that read blocked the
            // test thread and the gate was never released. Queue the connection
            // instead and keep the task incomplete until that work runs.
            mock.Setup(handler => handler.ConnectTo(It.IsAny<ServerEntity>()))
                .Returns(() =>
                {
                    var ready = new TaskCompletionSource<ITikConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
                    ThreadPool.UnsafeQueueUserWorkItem(_ => ready.TrySetResult(Connection()), null);
                    return ready.Task;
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
