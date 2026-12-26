using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Application.Plan;
using PhotonBypass.Application.Plan.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Docs/43 D1/D8/D9: the settlement syncs the account's usage right before the
/// remaining is read and writes nothing while the usage cannot be made fresh;
/// the dashboard refresh turns the same outcomes into user-facing answers.
/// </summary>
public class SettlementTrafficRefreshTest : UnitLevelServiceInitializer
{
    private const long Gig = StaticValues.BytesInGigLong;

    private const string SettlementMessage =
        "به‌روزرسانی اطلاعات مصرف حساب در حال حاضر ممکن نیست؛ لطفاً چند لحظه بعد دوباره تلاش کنید.";

    private const string BusyMessage = "چند ثانیه بعد دوباره تلاش کنید.";

    private const string FailureMessage = "به‌روزرسانی وضعیت مصرف در حال حاضر ممکن نیست؛ لطفاً بعداً تلاش کنید.";

    private static RenewalEntity? pushed_renewal;
    private static VpnAccountEntity? refreshed_account;

    private readonly Mock<IAccountRadiusSyncService> radius_moq = CreateRadiusMoq();

    private readonly Mock<ISessionRadiusSyncService> session_moq = new();

    public SettlementTrafficRefreshTest()
    {
        pushed_renewal = null;
        refreshed_account = null;
    }

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        // registered last: they win over the real adapters of the host
        builder.Services.AddLazyTransient(provider => radius_moq.Object);
        builder.Services.AddLazyTransient(provider => session_moq.Object);
    }

    [Fact]
    public async Task UsageIsSynced_BeforeTheRemainingIsRead()
    {
        using var scope = App.Services.CreateScope();

        var plan = CurrentPlan(traffic_left: 20 * Gig);
        var order = new List<string>();

        SeedPurchase(scope, plan);

        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>()
            .Setup(repository => repository.GetPlanState(2))
            .ReturnsAsync(plan)
            .Callback(() => order.Add("state"));

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .Callback<VpnAccountEntity>(account =>
            {
                refreshed_account = account;
                order.Add("sync");

                // the worker last polled a while ago: 15G was consumed since
                plan.TrafficLeft = 5 * Gig;
            })
            .ReturnsAsync(TrafficRefreshOutcome.Refreshed);

        var result = await Settle(scope);

        result.Code.Should().BeGreaterThanOrEqualTo(200);
        result.Code.Should().BeLessThan(300);

        refreshed_account.Should().NotBeNull();
        refreshed_account!.Id.Should().Be(2);

        // the sync runs before the settlement's first plan-state read
        order.Should().HaveElementAt(0, "sync");

        // the fresh input still leaves the head 5 GB: the new grant queues behind it and is
        // not pushed (the stale input would have done the same here — the head stays usable)
        NewestRenewal(scope).State.Should().Be(RenewalState.Queued);
        pushed_renewal.Should().BeNull();
    }

    [Fact]
    public async Task BusyRealm_StopsTheSettlementBeforeAnythingIsWritten()
    {
        using var scope = App.Services.CreateScope();

        SeedPurchase(scope, CurrentPlan(traffic_left: 20 * Gig));

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .ReturnsAsync(TrafficRefreshOutcome.Busy);

        var action = () => Settle(scope);

        (await action.Should().ThrowAsync<UserException>()).Which.UserMessage.Should().Be(SettlementMessage);

        AssertNothingWritten(scope);
    }

    [Fact]
    public async Task FailedSync_StopsTheSettlementBeforeAnythingIsWritten()
    {
        using var scope = App.Services.CreateScope();

        SeedPurchase(scope, CurrentPlan(traffic_left: 20 * Gig));

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .ThrowsAsync(new Exception("the tunnel is down"));

        var action = () => Settle(scope);

        var error = (await action.Should().ThrowAsync<UserException>()).Which;

        error.UserMessage.Should().Be(SettlementMessage);
        error.InnerException.Should().BeOfType<Exception>().Which.Message.Should().Be("the tunnel is down");

        AssertNothingWritten(scope);
    }

    [Fact]
    public async Task DataPlaneWithoutTheAbility_SettlesOnThePeriodicData()
    {
        using var scope = App.Services.CreateScope();

        SeedPurchase(scope, CurrentPlan(traffic_left: 20 * Gig));

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .ReturnsAsync(TrafficRefreshOutcome.Unsupported);

        var result = await Settle(scope);

        result.Code.Should().BeLessThan(300);
        NewestRenewal(scope).State.Should().Be(RenewalState.Queued);
    }

    [Fact]
    public async Task UnconfiguredSync_SettlesToo_TheZeroOutcomeIsTheBenignOne()
    {
        using var scope = App.Services.CreateScope();

        // no setup at all: whatever has not declared an outcome must never
        // stop a settlement (the enum's zero value is Unsupported on purpose)
        SeedPurchase(scope, CurrentPlan(traffic_left: 20 * Gig));

        var result = await Settle(scope);

        result.Code.Should().BeLessThan(300);
        NewestRenewal(scope).State.Should().Be(RenewalState.Queued);
    }

    [Fact]
    public async Task RefreshPlanState_DataPlaneWithoutTheAbility_AnswersTheCurrentState()
    {
        using var scope = App.Services.CreateScope();

        var plan = CurrentPlan(traffic_left: 20 * Gig);

        SeedPurchase(scope, plan);

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .ReturnsAsync(TrafficRefreshOutcome.Unsupported);

        var result = await scope.ServiceProvider.GetRequiredService<IPlanApplication>().RefreshPlanState(2);

        result.Code.Should().BeLessThan(300);
        // Docs/50 D3: the current grant's own percent — remaining over its
        // allowance (the reader knows no usage, so the grant reads full)
        result.Data!.RemainsTrafficPercent.Should().Be(100);
        result.Data.SimultaneousUserCount.Should().Be(1);

        session_moq.Verify(x => x.RefreshAccountTraffic(It.Is<VpnAccountEntity>(account => account.Id == 2)), Times.Once);
    }

    [Fact]
    public async Task RefreshPlanState_BusyRealm_IsAUserFacingRetry()
    {
        using var scope = App.Services.CreateScope();

        SeedPurchase(scope, CurrentPlan(traffic_left: 20 * Gig));

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .ReturnsAsync(TrafficRefreshOutcome.Busy);

        var action = () => scope.ServiceProvider.GetRequiredService<IPlanApplication>().RefreshPlanState(2);

        (await action.Should().ThrowAsync<UserException>()).Which.UserMessage.Should().Be(BusyMessage);
    }

    [Fact]
    public async Task RefreshPlanState_FailedRead_IsAUserFacingFailure()
    {
        using var scope = App.Services.CreateScope();

        SeedPurchase(scope, CurrentPlan(traffic_left: 20 * Gig));

        session_moq.Setup(x => x.RefreshAccountTraffic(It.IsAny<VpnAccountEntity>()))
            .ThrowsAsync(new Exception("the tunnel is down"));

        var action = () => scope.ServiceProvider.GetRequiredService<IPlanApplication>().RefreshPlanState(2);

        (await action.Should().ThrowAsync<UserException>()).Which.UserMessage.Should().Be(FailureMessage);
    }

    private static RenewalEntity NewestRenewal(IServiceScope scope)
    {
        return scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data
            .Where(row => row.VpnAccountId == 2).MaxBy(row => row.Id)!;
    }

    private void AssertNothingWritten(IServiceScope scope)
    {
        pushed_renewal.Should().BeNull();

        radius_moq.Verify(x => x.SyncUserAndActive(It.IsAny<VpnAccountEntity>(), It.IsAny<RenewalEntity>()), Times.Never);

        // the seed credit only: no debit row
        scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>().Data[99]
            .Should().ContainSingle().Which.Amount.Should().Be(1500);

        // no settlement-written row (Docs/50 phase 5): account 2's fixture
        // renewal row stays — the timeline seed — but nothing new is saved
        scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data
            .Should().NotContain(renewal => renewal.VpnAccountId == 2 && renewal.Id > 100);
    }

    private static PlanStateEntity CurrentPlan(long traffic_left)
    {
        return new PlanStateEntity
        {
            Id = 2,
            Username = "User2",
            Status = VpnAccountStatus.Active,
            SimultaneousUser = 1,
            RealmId = 1,
            TrafficLimit = 25 * Gig,
            TimeLimitInDays = 120,
            ExpirationDate = DateTime.Now.AddDays(10),
            TrafficLeft = traffic_left,
        };
    }

    private static void SeedPurchase(IServiceScope scope, PlanStateEntity current_plan)
    {
        scope.ServiceProvider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User2");

        scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>().Data[99] =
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

        // the replayed invoice (Docs/29): a legacy row issued before the quote snapshot
        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7060,
            UserId = 99,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 120 روزه و 2 کاربره",
            TotalPrice = 130,
            Payable = 130,
            Action = "User2t|2u|120d|25g",
        });
    }

    private static Task<ApiResult<RenewalResult>> Settle(IServiceScope scope)
    {
        return scope.ServiceProvider.GetRequiredService<IPlanApplication>()
            .SettlePurchase(99, 1, "User2t|2u|120d|25g", 7060);
    }

    private static Mock<IAccountRadiusSyncService> CreateRadiusMoq()
    {
        var moq = new Mock<IAccountRadiusSyncService>();

        moq.Setup(x => x.SyncUserAndActive(It.IsAny<VpnAccountEntity>(), It.IsAny<RenewalEntity>()))
            .Callback<VpnAccountEntity, RenewalEntity>((_, renewal) => pushed_renewal = renewal)
            .Returns(Task.CompletedTask);

        return moq;
    }
}
