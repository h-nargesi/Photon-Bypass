using FluentAssertions;
using Moq;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockXuiPanel;
using PhotonBypass.Xui.Application;

namespace PhotonBypass.Test.Facts.Xui;

/// <summary>
/// Docs/46 D2/D3: the migration-cohort traffic re-balance — one legacy row
/// per account carries the seeded usage the view's TrafficData sum has never
/// seen; align additionally re-pins the stacked quota to what x-ui enforces.
/// </summary>
public class XuiTrafficRebaselineTest : UnitLevelServiceInitializer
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

        // Docs/50 phase 5: the fixture renewal rows of the other realm-1
        // accounts would join the re-baseline run — this class seeds account 4
        // (renewal 2) as the only case under test
        scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Data.RemoveAll(row => row.Id != 2);
    }

    [Fact]
    public async Task MigratedAccount_DryRunReportsTheDeficitAndWritesNothing()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User4", "uuid-4", 400, 600);
        api_moq.Clients.Single().TotalTrafficBytes = 10;

        var renewal = renewal_moq.Data.Single(r => r.Id == 2);
        renewal.TrafficLimit = 10;
        renewal.CumulativeTrafficLeft = 10;
        renewal.TrafficUsed = 8;
        renewal.LastSeenCounter = 8;

        var service = scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>();

        var preview = await service.Run(dry_run: true, align: false);

        var row = preview.Should().ContainSingle().Subject;
        row.Username.Should().Be("User4");
        row.Action.Should().Be("dry-run:legacy-inserted");
        row.DeficitBytes.Should().Be(8);
        row.TrafficUsedBytes.Should().Be(8);
        row.TrafficDataSumBytes.Should().Be(0);
        row.XuiQuotaBytes.Should().Be(10);

        traffic_moq.Data.Should().NotContain(row => row.VpnAccountId == 4);
    }

    [Fact]
    public async Task MigratedAccount_WriteInsertsOneLegacyRowAndIsIdempotent()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User4", "uuid-4", 400, 600);
        api_moq.Clients.Single().TotalTrafficBytes = 10;

        var renewal = renewal_moq.Data.Single(r => r.Id == 2);
        renewal.TrafficLimit = 10;
        renewal.CumulativeTrafficLeft = 10;
        renewal.TrafficUsed = 8;
        renewal.LastSeenCounter = 8;

        var service = scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>();

        var report = await service.Run(dry_run: false, align: false);

        report.Should().ContainSingle().Which.Action.Should().Be("legacy-inserted");

        var legacy = traffic_moq.Data.Single(row => row.VpnAccountId == 4);
        legacy.SessionId.Should().Be("xui:4:2:legacy");
        legacy.TotalData.Should().Be(8);
        legacy.NasId.Should().Be(XuiServer.Id);
        // the lump splits by the live up/down ratio (400 of 1000)
        legacy.DataOut.Should().Be(3);
        legacy.DataIn.Should().Be(5);
        // one day before the renewal's purchase — the pre-panel past, no
        // fabricated daily history (Docs/17 D8)
        legacy.StartSession.Should().Be(renewal.Created.Date.AddDays(-1));
        legacy.EndSession.Should().Be(legacy.StartSession.AddDays(1));

        // the column the decision reads is untouched without align
        renewal_moq.Data.Single(r => r.Id == 2).CumulativeTrafficLeft.Should().Be(10);

        // idempotent: the legacy row's session id answers the second run
        var again = await service.Run(dry_run: false, align: false);

        again.Should().ContainSingle().Which.Action.Should().Be("skipped:already-rebaselined");
        traffic_moq.Data.Should().ContainSingle(row => row.VpnAccountId == 4);
    }

    [Fact]
    public async Task OverGrantedPurchase_WithAlign_PinsTheEnforcedQuotaAndClosesTheGap()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User4", "uuid-4", 0, 0);
        api_moq.Clients.Single().TotalTrafficBytes = 10;

        var predecessor = renewal_moq.Data.Single(r => r.Id == 2);
        predecessor.TrafficLimit = 10;
        predecessor.CumulativeTrafficLeft = 10;
        predecessor.TrafficUsed = 10;

        renewal_moq.Data.Add(new RenewalEntity
        {
            Id = 900,
            VpnAccountId = 4,
            TrafficLimit = 10,
            // stacked on the phantom full remaining — the over-grant
            CumulativeTrafficLeft = 20,
            TrafficUsed = 0,
            LastSeenCounter = 0,
            LastPollTime = DateTime.Now,
        });

        var service = scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>();

        var report = await service.Run(dry_run: false, align: true);

        var row = report.Should().ContainSingle().Subject;
        row.Action.Should().Be("aligned+legacy-inserted");
        row.OldCumulativeTrafficLeft.Should().Be(20);
        row.NewCumulativeTrafficLeft.Should().Be(10);

        renewal_moq.Data.Single(r => r.Id == 900).CumulativeTrafficLeft.Should().Be(10);

        // the band end is 20 (10 + 10): the legacy row closes the gap to the
        // enforced quota — 20 - 10 + 0 - 0
        var legacy = traffic_moq.Data.Single(t => t.VpnAccountId == 4);
        legacy.SessionId.Should().Be("xui:4:900:legacy");
        legacy.TotalData.Should().Be(10);
    }

    [Fact]
    public async Task OverGrantedPurchase_WithoutAlign_StaysUntouched()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        api_moq.AddClient("User4", "uuid-4", 0, 0);
        api_moq.Clients.Single().TotalTrafficBytes = 10;

        var predecessor = renewal_moq.Data.Single(r => r.Id == 2);
        predecessor.TrafficLimit = 10;
        predecessor.CumulativeTrafficLeft = 10;
        predecessor.TrafficUsed = 10;

        renewal_moq.Data.Add(new RenewalEntity
        {
            Id = 900,
            VpnAccountId = 4,
            TrafficLimit = 10,
            CumulativeTrafficLeft = 20,
            TrafficUsed = 0,
            LastSeenCounter = 0,
            LastPollTime = DateTime.Now,
        });

        var service = scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>();

        var report = await service.Run(dry_run: false, align: false);

        // the business decision is open: without align the panel keeps its own
        // numbers and the missing-history write is a no-op for this account
        report.Should().ContainSingle().Which.Action.Should().Be("skipped:no-deficit");
        renewal_moq.Data.Single(r => r.Id == 900).CumulativeTrafficLeft.Should().Be(20);
        traffic_moq.Data.Should().NotContain(t => t.VpnAccountId == 4);
    }

    [Fact]
    public async Task AccountWithoutAnXuiClient_SkipsWithReason()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        var renewal = renewal_moq.Data.Single(r => r.Id == 2);
        renewal.TrafficLimit = 10;
        renewal.CumulativeTrafficLeft = 10;
        renewal.TrafficUsed = 8;

        var service = scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>();

        var report = await service.Run(dry_run: false, align: false);

        report.Should().ContainSingle().Which.Action.Should().Be("skipped:no-x-ui-client");
        traffic_moq.Data.Should().NotContain(row => row.VpnAccountId == 4);
    }

    [Fact]
    public async Task Align_WithNegativeDeficit_SkipsWithoutChangingQuota()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        api_moq.AddClient("User4", "uuid-4", 0, 0);
        api_moq.Clients.Single().TotalTrafficBytes = 10;

        var renewal = renewal_moq.Data.Single(r => r.Id == 2);
        renewal.TrafficLimit = 10;
        renewal.CumulativeTrafficLeft = 20;
        renewal.TrafficUsed = 0;
        await traffic_moq.Object.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = 4,
                NasId = XuiServer.Id,
                SessionId = "xui:4:2:today",
                StartSession = DateTime.Today,
                DataIn = 20,
            },
        ]);

        var report = await scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>()
            .Run(dry_run: false, align: true);

        report.Should().ContainSingle().Which.Action.Should().Be("skipped:negative-deficit");
        renewal_moq.Data.Single(r => r.Id == 2).CumulativeTrafficLeft.Should().Be(20);
        traffic_moq.Data.Should().ContainSingle(row => row.VpnAccountId == 4);
    }

    [Fact]
    public async Task LargeLegacyDeficit_SplitsWithoutLongMultiplicationOverflow()
    {
        using var scope = App.Services.CreateScope();
        UseXuiServer(scope);

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_moq = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var quarter_max = long.MaxValue / 4;
        api_moq.AddClient("User4", "uuid-4", quarter_max, quarter_max);
        api_moq.Clients.Single().TotalTrafficBytes = 1;

        var renewal = renewal_moq.Data.Single(r => r.Id == 2);
        renewal.TrafficLimit = long.MaxValue;
        renewal.CumulativeTrafficLeft = long.MaxValue;
        renewal.TrafficUsed = long.MaxValue / 2;
        renewal.LastSeenCounter = renewal.TrafficUsed;

        var report = await scope.ServiceProvider.GetRequiredService<IXuiTrafficRebaseline>()
            .Run(dry_run: false, align: false);

        report.Should().ContainSingle().Which.Action.Should().Be("legacy-inserted");

        var legacy = traffic_moq.Data.Single(row => row.VpnAccountId == 4);
        legacy.TotalData.Should().Be(renewal.TrafficUsed);
        legacy.DataIn.Should().BeGreaterThan(0);
        legacy.DataOut.Should().BeGreaterThan(0);
    }
}
