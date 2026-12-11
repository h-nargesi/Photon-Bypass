using FluentAssertions;
using Moq;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockXuiPanel;
using PhotonBypass.Xui.Application;

namespace PhotonBypass.Test.Facts.Radius;

/// <summary>
/// Docs/43 D4: the dispatcher asks the data plane behind a server whether it
/// can sync one account's usage, and routes to the first server of the realm
/// that answers yes — the layers above never learn the kind.
/// </summary>
public class SessionTrafficRefreshDispatchTest : UnitLevelServiceInitializer
{
    private static readonly VpnAccountEntity Account = new()
    {
        Id = 3,
        UserId = 3,
        RealmId = 1,
        Username = "User3",
        VpnPassword = "uuid-1",
        Status = VpnAccountStatus.Active,
    };

    [Fact]
    public void SupportsTrafficRefresh_IsAskedOfTheDataPlane()
    {
        using var scope = App.Services.CreateScope();

        var dispatcher = scope.ServiceProvider.GetRequiredService<ISessionRadiusSyncService>();

        dispatcher.SupportsTrafficRefresh(NewServer(51, ServerFeature.Xui | ServerFeature.V2ray)).Should().BeTrue();
        dispatcher.SupportsTrafficRefresh(NewServer(52, ServerFeature.UserManager)).Should().BeFalse();
        dispatcher.SupportsTrafficRefresh(NewServer(53, ServerFeature.RadiusDesk)).Should().BeFalse();

        // a server with no sync key has no abilities — and is no error
        dispatcher.SupportsTrafficRefresh(NewServer(54, ServerFeature.V2ray)).Should().BeFalse();
    }

    [Fact]
    public async Task RefreshAccountTraffic_RealmWithoutTheAbility_IsUnsupportedWithoutARead()
    {
        using var scope = App.Services.CreateScope();

        scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>()
            .Setup(repository => repository.GetActiveRadiusInRealmOrAll(1))
            .ReturnsAsync([NewServer(52, ServerFeature.UserManager)]);

        var outcome = await scope.ServiceProvider.GetRequiredService<ISessionRadiusSyncService>().RefreshAccountTraffic(Account);

        outcome.Should().Be(TrafficRefreshOutcome.Unsupported);
        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAccountTraffic_RealmWithTheAbility_ReachesItsAdapter()
    {
        using var scope = App.Services.CreateScope();

        scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>()
            .Setup(repository => repository.GetActiveRadiusInRealmOrAll(1))
            .ReturnsAsync([NewServer(52, ServerFeature.UserManager), NewServer(51, ServerFeature.Xui)]);

        // a poll younger than the minimum age: the adapter answers from its own state
        scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Data.Single(renewal => renewal.VpnAccountId == Account.Id)
            .LastPollTime = DateTime.Now;

        var outcome = await scope.ServiceProvider.GetRequiredService<ISessionRadiusSyncService>().RefreshAccountTraffic(Account);

        outcome.Should().Be(TrafficRefreshOutcome.Fresh);
        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAccountTraffic_PicksTheServerTheWorkerCollectsFrom()
    {
        using var scope = App.Services.CreateScope();

        // two x-ui servers in one realm: the worker reads the first of its own
        // listing, the on-demand path the first supporting one of the realm's
        var first = NewServer(51, ServerFeature.Xui);
        var second = NewServer(52, ServerFeature.Xui);

        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        server_moq.Setup(repository => repository.GetAllActiveRadius()).ReturnsAsync([second, first]);
        server_moq.Setup(repository => repository.GetActiveRadiusInRealmOrAll(1)).ReturnsAsync([second, first]);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient(Account.Username, "uuid-1", 400, 600);

        var renewal = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == Account.Id);
        renewal.LastSeenCounter = 100;
        renewal.LastPollTime = DateTime.Now.AddMinutes(-5);
        renewal.TrafficUsed = 100;

        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var before_rows = traffic_moq.Data.Count;

        var outcome = await scope.ServiceProvider.GetRequiredService<ISessionRadiusSyncService>().RefreshAccountTraffic(Account);

        outcome.Should().Be(TrafficRefreshOutcome.Refreshed);
        traffic_moq.Data.Skip(before_rows).Should().OnlyContain(row => row.NasId == second.Id);

        await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

        traffic_moq.Data.Skip(before_rows).Should().HaveCountGreaterThan(0).And.OnlyContain(row => row.NasId == second.Id);
    }

    private static ServerEntity NewServer(int id, ServerFeature features)
    {
        return new ServerEntity
        {
            Id = id,
            IsActive = true,
            RealmId = 1,
            Name = $"Server{id}",
            IpAddress = $"10.0.0.{id}",
            DomainName = $"srv{id}.photon-bypass.com",
            Features = features,
        };
    }
}
