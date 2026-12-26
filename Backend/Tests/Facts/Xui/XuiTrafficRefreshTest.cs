using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ServerBridge;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockXuiPanel;
using PhotonBypass.Xui.Application;
using PhotonBypass.Xui.WebService;

namespace PhotonBypass.Test.Facts.Xui;

/// <summary>
/// Docs/43 D5–D7: the on-demand sync of one account shares the worker's writer
/// core and its per-realm token, never the realm throttle, and lists the server
/// only when the account is stale.
/// </summary>
public class XuiTrafficRefreshTest : UnitLevelServiceInitializer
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

    private static readonly VpnAccountEntity Account = new()
    {
        Id = 3,
        UserId = 3,
        RealmId = 3,
        Username = "User3",
        VpnPassword = "uuid-1",
        Status = VpnAccountStatus.Active,
    };

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        // the Busy path must not wait the production queue time
        builder.Configuration["XuiTrafficOptions:RefreshWaitSeconds"] = "1";
    }

    private static void UseXuiServer(IServiceScope scope)
    {
        scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>()
            .Setup(repository => repository.GetAllActiveRadius())
            .ReturnsAsync(new List<ServerEntity> { XuiServer });
    }

    private static RenewalEntity Anchor(IServiceScope scope, int account_id, long counter, DateTime? polled)
    {
        var renewal = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Data.Single(r => r.VpnAccountId == account_id);

        renewal.TrafficUsed = counter;
        renewal.LastActiveTime = null;

        // Docs/50 phase 6: the counter anchor lives on the account's data-plane
        // binding, never on the renewal
        var binding_moq = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>();

        binding_moq.Data.RemoveAll(binding => binding.AccountId == account_id);
        binding_moq.Data.Add(new DataPlaneBindingEntity
        {
            AccountId = account_id,
            ServerId = XuiServer.Id,
            CounterAnchor = counter,
            LastPollAt = polled,
        });

        return renewal;
    }

    private static int Listings(IServiceScope scope)
    {
        return scope.ServiceProvider.GetRequiredService<XuiApiMoq>()
            .Invocations.Count(invocation => invocation.Method.Name == nameof(IXuiApi.ListClientTraffic));
    }

    [Fact]
    public async Task RefreshAccount_WritesOnlyTheTargetAccount()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 400, 600);
        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User4", "uuid-2", 700, 300);

        Anchor(scope, 3, 500, DateTime.Now.AddMinutes(-5));
        var other_binding_poll = DateTime.Now.AddMinutes(-5);
        Anchor(scope, 4, 1000, other_binding_poll);

        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var before_rows = traffic_moq.Data.Count;

        var outcome = await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, Account);

        outcome.Should().Be(TrafficRefreshOutcome.Refreshed);

        var stored = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == 3);
        stored.TrafficUsed.Should().Be(1000);

        var binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 3);
        binding.CounterAnchor.Should().Be(1000);
        binding.LastPollAt.Should().BeAfter(DateTime.Now.AddMinutes(-1));

        var untouched = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == 4);
        untouched.TrafficUsed.Should().Be(1000);

        var untouched_binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 4);
        untouched_binding.CounterAnchor.Should().Be(1000);
        untouched_binding.LastPollAt.Should().Be(other_binding_poll);

        traffic_moq.Data.Count.Should().Be(before_rows + 1);

        var row = traffic_moq.Data.Last();
        row.VpnAccountId.Should().Be(3);
        row.NasId.Should().Be(XuiServer.Id);
        row.TotalData.Should().Be(500);
    }

    [Fact]
    public async Task RefreshAccount_RecentPoll_IsFreshWithoutARead()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 400, 600);

        var polled = DateTime.Now.AddSeconds(-5);

        Anchor(scope, 3, 500, polled);

        var outcome = await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, Account);

        outcome.Should().Be(TrafficRefreshOutcome.Fresh);
        Listings(scope).Should().Be(0);

        var stored = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == 3);
        stored.TrafficUsed.Should().Be(500);

        var binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 3);
        binding.CounterAnchor.Should().Be(500);
        binding.LastPollAt.Should().Be(polled);
    }

    [Fact]
    public async Task RefreshAccount_AccountWithoutARenewal_IsFreshWithoutARead()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User7", "uuid-7", 400, 600);

        // Docs/50 phase 5: account 7 carries no renewal row in the fixture —
        // an account without a grant answers Fresh without a remote read
        var account = new VpnAccountEntity { Id = 7, UserId = 7, RealmId = 1, Username = "User7", Status = VpnAccountStatus.Active };

        var outcome = await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, account);

        outcome.Should().Be(TrafficRefreshOutcome.Fresh);
        Listings(scope).Should().Be(0);
    }

    [Fact]
    public async Task RefreshAccount_NoCounterOnTheServer_ReportsRefreshedWithoutWriting()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        // the listing carries no row for User3: its client was removed (sweep) or never listed
        var polled = DateTime.Now.AddMinutes(-5);

        Anchor(scope, 3, 500, polled);

        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var before_rows = traffic_moq.Data.Count;

        var outcome = await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, Account);

        outcome.Should().Be(TrafficRefreshOutcome.Refreshed);
        Listings(scope).Should().Be(1);
        traffic_moq.Data.Count.Should().Be(before_rows);

        var stored = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == 3);
        stored.TrafficUsed.Should().Be(500);

        var binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 3);
        binding.LastPollAt.Should().Be(polled);
    }

    [Fact]
    public async Task RefreshAccount_RealmTokenHeld_IsBusy()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 400, 600);

        Anchor(scope, 3, 500, DateTime.Now.AddMinutes(-5));

        var synchronization = scope.ServiceProvider.GetRequiredService<ResourceSynchronization>();

        using var held = await synchronization.GetToken(XuiTrafficSync.TrafficSyncTokenPrefix + XuiServer.RealmId);

        var outcome = await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, Account);

        outcome.Should().Be(TrafficRefreshOutcome.Busy);

        Listings(scope).Should().Be(0);

        var stored = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == 3);
        stored.TrafficUsed.Should().Be(500);
    }

    [Fact]
    public async Task RefreshAccount_WriteFailure_ChangesNothing()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 400, 600);

        Anchor(scope, 3, 500, DateTime.Now.AddMinutes(-5));

        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var before_rows = traffic_moq.Data.Count;

        traffic_moq.OnBachSave += _ => throw new Exception("traffic write failed");

        var action = () => scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, Account);

        await action.Should().ThrowAsync<Exception>().WithMessage("*traffic write failed*");

        traffic_moq.Data.Count.Should().Be(before_rows);

        var stored = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Single(r => r.VpnAccountId == 3);
        stored.TrafficUsed.Should().Be(500);

        var binding = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>()
            .Data.Single(b => b.AccountId == 3);
        binding.CounterAnchor.Should().Be(500);
    }

    [Fact]
    public async Task RefreshAccount_NeverTakesTheRealmThrottle()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 400, 600);

        Anchor(scope, 3, 500, DateTime.Now.AddMinutes(-5));

        var outcome = await scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().RefreshAccount(XuiServer, Account);

        outcome.Should().Be(TrafficRefreshOutcome.Refreshed);

        // the throttle is the worker's cadence guard: an on-demand stamp would
        // starve the worker for this realm (Docs/43 D5)
        scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>().Invocations
            .Should().NotContain(invocation => invocation.Method.Name == nameof(IRealmRepository.TryLockTrafficSync));
    }

    [Fact]
    public async Task Run_WaitsForTheRealmToken()
    {
        using var scope = App.Services.CreateScope();

        UseXuiServer(scope);

        scope.ServiceProvider.GetRequiredService<XuiApiMoq>().AddClient("User3", "uuid-1", 400, 600);

        Anchor(scope, 3, 500, DateTime.Now.AddMinutes(-5));

        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var before_rows = traffic_moq.Data.Count;

        var synchronization = scope.ServiceProvider.GetRequiredService<ResourceSynchronization>();
        Task run_task;

        using (var held = await synchronization.GetToken(XuiTrafficSync.TrafficSyncTokenPrefix + XuiServer.RealmId))
        {
            run_task = scope.ServiceProvider.GetRequiredService<IXuiTrafficSync>().Run();

            // the worker queues behind the holder and writes nothing meanwhile
            (await Task.WhenAny(run_task, Task.Delay(300))).Should().NotBeSameAs(run_task);
            traffic_moq.Data.Count.Should().Be(before_rows);
        }

        await run_task;

        traffic_moq.Data.Count.Should().Be(before_rows + 1);
    }
}
