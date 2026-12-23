using FluentAssertions;
using Moq;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockXuiPanel;
using PhotonBypass.Xui.Application;

namespace PhotonBypass.Test.Facts.Xui;

public class XuiTrafficSyncTest : UnitLevelServiceInitializer
{
    private static readonly ServerEntity XuiServer = new()
    {
        Id = 50,
        IsActive = true,
        RealmId = 1,
        Name = "XuiServer",
        IpAddress = "10.0.0.50",
        DomainName = "xui.photon-bypass.com",
        Features = ServerFeature.Xui | ServerFeature.V2ray,
    };

    private static void UseXuiServer(IServiceScope scope)
    {
        scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>()
            .Setup(repository => repository.GetAllActiveRadius())
            .ReturnsAsync(new List<ServerEntity> { XuiServer });
    }

    [Fact]
    public async Task SuccessfulPoll_WritesRowsAndRenewalColumnsTogether()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User3", "uuid-1", 400, 600);

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        renewal.TrafficUsed = 500;
        renewal.LastActiveTime = null;

        // Docs/50 phase 6: the counter anchor lives on the account's binding
        scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>().Data
            .Add(new DataPlaneBindingEntity
            {
                AccountId = 3,
                ServerId = XuiServer.Id,
                CounterAnchor = 500,
                LastPollAt = DateTime.Now.AddMinutes(-5),
            });

        var before_rows = traffic_moq.Data.Count;

        await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        var stored = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        stored.TrafficUsed.Should().Be(1000);
        stored.LastActiveTime.Should().NotBeNull();

        var binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 3);
        binding.CounterAnchor.Should().Be(1000);
        binding.LastPollAt.Should().NotBeNull();

        traffic_moq.Data.Count.Should().Be(before_rows + 1);

        var row = traffic_moq.Data.Last();
        row.VpnAccountId.Should().Be(3);
        row.NasId.Should().Be(XuiServer.Id);
        row.SessionId.Should().Be(XuiTrafficRow.SessionId(3, 1, DateTime.Now));
        row.TotalData.Should().Be(500);
    }

    /// <summary>
    /// Docs/50 phase 6, the deploy window of the D11 anchor copy: the previous release
    /// polled the renewal after the copy, so the copied binding is one delta behind.
    /// The collector must take the renewal's fresher columns — the counter difference
    /// from 600, not from the stale 500 — and then own the anchor itself.
    /// </summary>
    [Fact]
    public async Task RenewalPolledAfterTheCopy_IsNotChargedTwice()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 350, 350);

        var renewal = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        renewal.TrafficUsed = 600;
        renewal.LastSeenCounter = 600;
        renewal.LastPollTime = DateTime.Now.AddMinutes(-5);
        renewal.LastActiveTime = null;

        scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>().Data
            .Add(new DataPlaneBindingEntity
            {
                AccountId = 3,
                ServerId = XuiServer.Id,
                CounterAnchor = 500,
                LastPollAt = DateTime.Now.AddMinutes(-10),
            });

        await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        var stored = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        stored.TrafficUsed.Should().Be(700);

        var binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 3);
        binding.CounterAnchor.Should().Be(700);
    }

    [Fact]
    public async Task TrafficWriteFailure_RollsBackRowsAndRenewalColumns()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User3", "uuid-1", 400, 600);

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        renewal.LastSeenCounter = 500;
        renewal.LastPollTime = DateTime.Now.AddMinutes(-5);
        renewal.TrafficUsed = 500;
        renewal.LastActiveTime = null;

        var before_rows = traffic_moq.Data.Count;

        traffic_moq.OnBachSave += _ => throw new Exception("traffic write failed");

        await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        traffic_moq.Data.Count.Should().Be(before_rows);

        var stored = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        stored.LastSeenCounter.Should().Be(500);
        stored.TrafficUsed.Should().Be(500);
        stored.LastPollTime.Should().Be(renewal.LastPollTime);
        stored.LastActiveTime.Should().BeNull();
    }

    [Fact]
    public async Task RenewalWriteFailure_RollsBackTrafficRows()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User3", "uuid-1", 400, 600);

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        renewal.LastSeenCounter = 500;
        renewal.LastPollTime = DateTime.Now.AddMinutes(-5);
        renewal.TrafficUsed = 500;

        var before_rows = traffic_moq.Data.Count;

        renewal_moq.Setup(repository => repository.Save(It.IsAny<IEnumerable<RenewalEntity>>()))
            .ThrowsAsync(new Exception("renewal write failed"));

        await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        traffic_moq.Data.Count.Should().Be(before_rows);

        var stored = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        stored.TrafficUsed.Should().Be(500);
        stored.LastSeenCounter.Should().Be(500);
    }

    [Fact]
    public async Task UnknownClient_IsSkippedAsReconciliationSignal()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("GhostClient", "uuid-x", 100, 100);

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        renewal.LastSeenCounter = 500;
        renewal.LastPollTime = DateTime.Now.AddMinutes(-5);
        renewal.TrafficUsed = 500;

        var before_rows = traffic_moq.Data.Count;

        var action = () => scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        await action.Should().NotThrowAsync();

        traffic_moq.Data.Count.Should().Be(before_rows);
        renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1).TrafficUsed.Should().Be(500);
    }

    [Fact]
    public async Task RealmLockNotAcquired_SkipsTheServer()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var realm_moq = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User3", "uuid-1", 400, 600);

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1);
        renewal.LastSeenCounter = 500;
        renewal.LastPollTime = DateTime.Now.AddMinutes(-5);
        renewal.TrafficUsed = 500;

        var before_rows = traffic_moq.Data.Count;

        realm_moq.Setup(repository => repository.TryLockTrafficSync(It.IsAny<IEnumerable<int>>(), It.IsAny<int>()))
            .ReturnsAsync([]);

        await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        traffic_moq.Data.Count.Should().Be(before_rows);
        renewal_moq.Data.Single(r => r.VpnAccountId == 3 && r.Id == 1).TrafficUsed.Should().Be(500);
    }

    [Fact]
    public void FindTrafficDivergences_ReportsOverCountsAndIgnoresMissingSeedHistory()
    {
        // Docs/46 D4: absent legacy rows can leave the TrafficData sum below
        // the seeded renewal value; only an over-count is actionable.
        var renewal_dictionary = new Dictionary<int, RenewalEntity>
        {
            [1] = new RenewalEntity { Id = 11, TrafficUsed = 1000 },
            [2] = new RenewalEntity { Id = 12, TrafficUsed = 500 },
            [3] = new RenewalEntity { Id = 13, TrafficUsed = 800 },
        };

        var traffic_sums = new Dictionary<int, long>
        {
            // matches — no alarm
            [1] = 1000,
            // under-count explained by the missing migration baseline
            [2] = 200,
            // genuine over-count
            [3] = 900,
            // an account without a renewal entry is not the alarm's business
            [4] = 50,
        };

        var divergences = XuiTrafficSync.FindTrafficDivergences(renewal_dictionary, traffic_sums);

        divergences.Should().ContainSingle().Which.Should().Be((3, renewal_dictionary[3], 900L));
    }
}
