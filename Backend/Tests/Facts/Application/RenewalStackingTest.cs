using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// D16 (Docs/17) — renewal stacking: expiry = max(now, current expiry) + days,
/// traffic quota = clamped cumulative remaining + the new share. Both values
/// are frozen once on the renewal row and handed to the radius push unchanged.
/// </summary>
public class RenewalStackingTest : UnitLevelServiceInitializer
{
    private const long Gig = StaticValues.BytesInGigLong;

    private static RenewalEntity? pushed_renewal;
    private static VpnAccountEntity? migrated_account;

    private readonly Mock<IAccountRadiusSyncService> radius_moq = CreateRadiusMoq();

    public RenewalStackingTest()
    {
        pushed_renewal = null;
        migrated_account = null;
    }

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddLazyTransient(provider => radius_moq.Object);
    }

    [Fact]
    public async Task EarlyRenewalWithRemaining_StacksTrafficAndExpiry()
    {
        var current_expiry = DateTime.Now.AddDays(10);

        var renewal = await BuyPlan(CurrentPlan(
            trafficLeft: 20 * Gig, trafficLimit: 25 * Gig, expiration: current_expiry));

        renewal.CumulativeTrafficLeft.Should().Be(45 * Gig);
        renewal.ExpirationDate.Should().Be(current_expiry.AddDays(renewal.TimeLimitInDays!.Value));

        // the radius push carries the stacked renewal itself (D16 push path)
        pushed_renewal.Should().BeSameAs(renewal);
        pushed_renewal!.CumulativeTrafficLeft.Should().Be(45 * Gig);
    }

    [Fact]
    public async Task ExpiredPlan_RestartsExpiryFromNowButKeepsTrafficRemaining()
    {
        DateTime before = DateTime.Now;

        var renewal = await BuyPlan(CurrentPlan(
            trafficLeft: 3 * Gig, trafficLimit: 25 * Gig, expiration: DateTime.Now.AddDays(-5)));

        renewal.CumulativeTrafficLeft.Should().Be(28 * Gig);
        renewal.ExpirationDate.Should().BeOnOrAfter(before.AddDays(renewal.TimeLimitInDays!.Value))
            .And.BeOnOrBefore(DateTime.Now.AddDays(renewal.TimeLimitInDays!.Value));
    }

    [Fact]
    public async Task UnlimitedCurrentPlan_MakesStackedQuotaUnlimitedButStacksExpiry()
    {
        var current_expiry = DateTime.Now.AddDays(3);

        var renewal = await BuyPlan(CurrentPlan(
            trafficLeft: null, trafficLimit: null, timeLimitInDays: 30, expiration: current_expiry));

        renewal.CumulativeTrafficLeft.Should().BeNull();
        renewal.ExpirationDate.Should().Be(current_expiry.AddDays(renewal.TimeLimitInDays!.Value));
    }

    [Fact]
    public async Task RealmChangeAtRenewal_KeepsTheStackedRemaining()
    {
        var renewal = await BuyPlan(CurrentPlan(
            trafficLeft: 20 * Gig, trafficLimit: 25 * Gig,
            expiration: DateTime.Now.AddDays(10), realm_id: 2, last_connect: DateTime.Now.AddDays(-10)),
            migrated_realm: 3);

        // stale activity (older than 7 days) moves the plan to the user-chosen
        // realm — the stacked remaining travels with it
        migrated_account!.RealmId.Should().Be(3);
        renewal.CumulativeTrafficLeft.Should().Be(45 * Gig);
    }

    [Fact]
    public async Task FirstPurchase_StacksNothingButTheOwnShare()
    {
        DateTime before = DateTime.Now;

        var renewal = await BuyPlan(new PlanStateEntity
        {
            Id = 2,
            Username = "User2",
            Status = VpnAccountStatus.Active,
        });

        renewal.CumulativeTrafficLeft.Should().Be(25 * Gig);
        renewal.ExpirationDate.Should().BeOnOrAfter(before.AddDays(renewal.TimeLimitInDays!.Value))
            .And.BeOnOrBefore(DateTime.Now.AddDays(renewal.TimeLimitInDays!.Value));
    }

    [Fact]
    public async Task OverdrawnTraffic_ClampsAtZeroBeforeStacking()
    {
        var renewal = await BuyPlan(CurrentPlan(
            trafficLeft: -5 * Gig, trafficLimit: 25 * Gig, expiration: DateTime.Now.AddDays(10)));

        renewal.CumulativeTrafficLeft.Should().Be(25 * Gig);
    }

    [Fact]
    public async Task MigratedXuiRenewal_StacksFromTheRenewalColumnsNotTheView()
    {
        // Docs/46 D1: a migrated renewal carries a seeded TrafficUsed that the
        // view's TrafficData sum has never seen — the stacking must read the
        // decision source (the renewal columns for x-ui), so only the real
        // remaining travels into the new plan, not the view's full quota
        var renewal = await BuyPlan(
            CurrentPlan(trafficLeft: 25 * Gig, trafficLimit: 25 * Gig, expiration: DateTime.Now.AddDays(10)),
            arrange: scope =>
            {
                // realm 1's radius server becomes an x-ui server: the usage
                // reader resolves the renewal columns instead of the view
                var server = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>().Data[1];
                server.Features = (server.Features & ~ServerFeature.UserManager) | ServerFeature.Xui;

                // the seeded usage (5 of 25 GB) and a fresh anchor, so the
                // settlement's usage sync short-circuits without a remote read
                scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Add(new RenewalEntity
                {
                    Id = 900,
                    VpnAccountId = 2,
                    TrafficLimit = 25 * Gig,
                    CumulativeTrafficLeft = 25 * Gig,
                    TrafficUsed = 5 * Gig,
                    LastSeenCounter = 5 * Gig,
                    LastPollTime = DateTime.Now,
                    ExpirationDate = DateTime.Now.AddDays(10),
                });
            });

        // (25 - 5) + 25 — the real remaining, not the view's 25 GB
        renewal.CumulativeTrafficLeft.Should().Be(45 * Gig);
    }

    private static PlanStateEntity CurrentPlan(
        long? trafficLeft, long? trafficLimit, DateTime? expiration,
        short? timeLimitInDays = 120, int? realm_id = null, DateTime? last_connect = null)
    {
        return new PlanStateEntity
        {
            Id = 2,
            Username = "User2",
            Status = VpnAccountStatus.Active,
            SimultaneousUser = 1,
            RealmId = realm_id ?? 1,
            TrafficLimit = trafficLimit,
            TimeLimitInDays = timeLimitInDays,
            LastConnectTime = last_connect,
            ExpirationDate = expiration,
            TrafficLeft = trafficLeft,
        };
    }

    private async Task<RenewalEntity> BuyPlan(PlanStateEntity current_plan, Action<IServiceScope>? arrange = null, int? migrated_realm = null)
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        // replay path: payer 99 buys a 25G/2u plan for target User2
        job_context.InjectJobContext(99, "User99", "User2");

        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 903,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>()
            .Setup(repository => repository.GetPlanState(2))
            .ReturnsAsync(current_plan);

        arrange?.Invoke(scope);

        var action = migrated_realm.HasValue
            ? $"User2t|2u|120d|25g|{migrated_realm.Value}r"
            : "User2t|2u|120d|25g";

        // the replayed invoice (Docs/29): a legacy row issued before the
        // quote snapshot — its price was fixed at issue time
        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7060,
            UserId = 99,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 120 روزه و 2 کاربره",
            TotalPrice = 130,
            Payable = 130,
            Action = action,
        });

        var result = await plan_app.SettlePurchase(99, 1, action, 7060);

        result.Code.Should().BeGreaterThanOrEqualTo(200);
        result.Code.Should().BeLessThan(300);

        return pushed_renewal ?? throw new InvalidOperationException("the radius push never ran");
    }

    private static Mock<IAccountRadiusSyncService> CreateRadiusMoq()
    {
        var moq = new Mock<IAccountRadiusSyncService>();

        moq.Setup(x => x.SyncUserAndActive(It.IsAny<VpnAccountEntity>(), It.IsAny<RenewalEntity>()))
            .Callback<VpnAccountEntity, RenewalEntity>((_, renewal) => pushed_renewal = renewal)
            .Returns(Task.CompletedTask);

        moq.Setup(x => x.MigrateUserRealm(It.IsAny<VpnAccountEntity>(), It.IsAny<int>(), It.IsAny<RenewalEntity>()))
            .Callback<VpnAccountEntity, int, RenewalEntity>((account, new_realm, renewal) =>
            {
                account.RealmId = new_realm; // the real service pins the new realm
                migrated_account = account;
                pushed_renewal = renewal; // migration path: SyncUserAndActive runs inside it
            })
            .Returns(Task.CompletedTask);

        return moq;
    }
}
