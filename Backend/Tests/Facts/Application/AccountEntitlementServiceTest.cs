using FluentAssertions;
using Moq;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Docs/50 phase 4 (shadow): the AccountEntitlement materializer runs the timeline engine
/// over the legacy cohort heads and writes one row per account — beside the PlanState view,
/// never read by a decision path. The engine's current-grant answer must equal the decision
/// source; an unchanged pass writes nothing; a change bumps the version.
/// </summary>
public class AccountEntitlementServiceTest : UnitLevelServiceInitializer
{
    [Fact]
    public async Task Run_MaterializesTheLegacyHead_BesideTheView()
    {
        using var scope = App.Services.CreateScope();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var entitlement_moq = scope.ServiceProvider.GetRequiredService<AccountEntitlementRepositoryMoq>();

        // account 99's view row carries a live plan; give it its head renewal
        renewal_moq.Data.Add(new RenewalEntity
        {
            Id = 900,
            VpnAccountId = 99,
            SimultaneousUser = 1,
            RateLimitInMeg = 4,
            TimeLimitInDays = 120,
            TrafficLimit = 1073741824,
            ExpirationDate = DateTime.Now.AddDays(111),
            WalletDebit = 3,
        });

        await scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>().Run();

        var row = entitlement_moq.Data.Should().ContainSingle(r => r.Id == 99).Which;

        row.CurrentGrantId.Should().Be(900);
        row.EffectiveExpiry.Should().BeCloseTo(DateTime.Now.AddDays(111), TimeSpan.FromMinutes(1));
        // the view row's remaining traffic (1073001004) — the engine reproduces
        // the decision source, the shadow contract of phase 4
        row.EffectiveTrafficLeft.Should().Be(1073001004);
        row.Connections.Should().Be((byte)1);
        row.Bandwidth.Should().Be((byte)4);
        row.QueuedCount.Should().Be(0);
        row.TailTrafficLeft.Should().Be(1073001004);
        row.Version.Should().Be(1);

        // every fixture account gets exactly one row
        entitlement_moq.Data.Should().OnlyContain(row => row.Version == 1);
        entitlement_moq.Data.Select(row => row.Id).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Run_AnUnchangedPass_WritesNothing()
    {
        using var scope = App.Services.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>();
        await service.Run();

        var entitlement_moq = scope.ServiceProvider.GetRequiredService<AccountEntitlementRepositoryMoq>();
        var versions = entitlement_moq.Data.ToDictionary(row => row.Id, row => row.Version);

        await service.Run();

        // an unchanged evaluation leaves every row untouched — the version is
        // the write signal of the phase-7 reconciler
        entitlement_moq.Data.ToDictionary(row => row.Id, row => row.Version)
            .Should().BeEquivalentTo(versions);
    }

    [Fact]
    public async Task Run_AChangedUsage_BumpsTheVersion()
    {
        using var scope = App.Services.CreateScope();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var plan_state_moq = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();
        var entitlement_moq = scope.ServiceProvider.GetRequiredService<AccountEntitlementRepositoryMoq>();

        renewal_moq.Data.Add(new RenewalEntity
        {
            Id = 900,
            VpnAccountId = 99,
            TimeLimitInDays = 120,
            TrafficLimit = 1073741824,
            ExpirationDate = DateTime.Now.AddDays(111),
            WalletDebit = 3,
        });

        var service = scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>();
        await service.Run();

        // the account consumed 5 MB more: the view row's remaining shrinks
        plan_state_moq.Data[99].TrafficLeft = 1073001004 - 5_000_000;

        await service.Run();

        var row = entitlement_moq.Data.Should().ContainSingle(r => r.Id == 99).Which;

        row.Version.Should().Be(2);
        row.EffectiveTrafficLeft.Should().Be(1073001004 - 5_000_000);
    }

    [Fact]
    public async Task Run_AnAccountWithoutRenewal_MaterializesNoGrant()
    {
        using var scope = App.Services.CreateScope();
        var entitlement_moq = scope.ServiceProvider.GetRequiredService<AccountEntitlementRepositoryMoq>();

        await scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>().Run();

        // account 7 has no renewal row in the fixture (and no view row)
        var row = entitlement_moq.Data.Should().ContainSingle(r => r.Id == 7).Which;

        row.CurrentGrantId.Should().BeNull();
        row.EffectiveExpiry.Should().BeNull();
        row.EffectiveTrafficLeft.Should().BeNull();
        row.TailEndAt.Should().BeNull();
        row.TailTrafficLeft.Should().BeNull();
        row.Version.Should().Be(1);
    }

    [Fact]
    public async Task Run_AnExhaustedLegacyHead_MaterializesNoGrant()
    {
        using var scope = App.Services.CreateScope();
        var entitlement_moq = scope.ServiceProvider.GetRequiredService<AccountEntitlementRepositoryMoq>();

        await scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>().Run();

        // account 3: the view row expired a week ago with 0 bytes left — its head
        // renewal (id 1) exists, the engine classifies the grant as ended
        var row = entitlement_moq.Data.Should().ContainSingle(r => r.Id == 3).Which;

        row.CurrentGrantId.Should().BeNull();
        row.EffectiveExpiry.Should().BeNull();
        row.EffectiveTrafficLeft.Should().BeNull();
        row.Version.Should().Be(1);
    }

    /// <summary>
    /// Docs/50 D11: once the cohort backfill (or a phase-7 transition) marks a grant
    /// consumed, the row must never re-enter the timeline. Mapped by its own limits, a
    /// consumed row with most of its quota "left" would come back as the current grant
    /// ahead of the real head.
    /// </summary>
    [Fact]
    public async Task EvaluateAccount_ATerminalRow_NeverReentersTheTimeline()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var plan_state_moq = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();
        var gig = StaticValues.BytesInGigLong;

        renewal_moq.Setup(repo => repo.GetTimelineByAccount(2))
            .ReturnsAsync(
            [
                new RenewalEntity
                {
                    Id = 900,
                    VpnAccountId = 2,
                    State = RenewalState.Consumed,
                    SimultaneousUser = 1,
                    TimeLimitInDays = 30,
                    TrafficLimit = 50 * gig,
                    WalletDebit = 90001,
                    Created = DateTime.Now.AddDays(-1),
                },
                new RenewalEntity
                {
                    Id = 901,
                    VpnAccountId = 2,
                    State = RenewalState.Active,
                    SimultaneousUser = 1,
                    TimeLimitInDays = 30,
                    TrafficLimit = 50 * gig,
                    WalletDebit = 90101,
                    Created = DateTime.Now,
                },
            ]);

        // the merged remaining covers both grants' shares — mapped by its own
        // limits, the consumed row would still show 10 GB "left" and win the head
        plan_state_moq.Setup(repo => repo.GetPlanState(2))
            .ReturnsAsync(new PlanStateEntity
            {
                Id = 2,
                Username = "User2",
                Status = VpnAccountStatus.Active,
                SimultaneousUser = 1,
                RealmId = 1,
                TrafficLimit = 50 * gig,
                TimeLimitInDays = 30,
                ExpirationDate = DateTime.Now.AddDays(40),
                TrafficLeft = 60 * gig,
            });

        var evaluation = await plan_app.EvaluateAccount(2);

        evaluation.Current!.Id.Should().Be(901);
        evaluation.QueuedCount.Should().Be(0);
        evaluation.Segments.Should().ContainSingle();
    }
}
