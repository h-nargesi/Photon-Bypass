using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockServerBridge;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// The hourly first-auth activation read-back (Docs/39 D13): an exact router
/// end-time wins; otherwise the earliest post-purchase traffic session starts
/// the plan, once and only once.
/// </summary>
public class FirstAuthActivationSyncTest : UnitLevelServiceInitializer
{
    /// <summary>Account 99 = User99, realm 1 (Server1, User Manager) in the fixtures.</summary>
    private const int AccountId = 99;

    /// <summary>The renewal id of the seeded pending activation.</summary>
    private const int RenewalId = 9001;

    private const long Traffic25G = 25L * 1073741824;

    [Fact]
    public async Task Run_CorrectsThePendingRenewalFromTheRouterEndTime()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        SeedPendingRenewal(renewal_repo, created: DateTime.Now.Date.AddDays(-21));

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == RenewalId);

        // the fixture row (user User99, profile-…-fa) carries end-time = today+10d:
        // the deadline the settlement wrote is replaced by the router's answer
        renewal.ExpirationDate.Should().Be(DateTime.Now.Date.AddDays(10));
        renewal.ActivationDate.Should().Be(DateTime.Now.Date.AddDays(-20));
    }

    [Fact]
    public async Task Run_IsIdempotent_AnAlreadyStampedRenewalStaysAsIs()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        // an activation that is already stamped (a second hour, the same rows)
        var stamped_activation = DateTime.Now.Date.AddDays(-5);
        var stamped_expiry = DateTime.Now.Date.AddDays(-5).AddDays(30);
        SeedPendingRenewal(renewal_repo, activation_date: stamped_activation, expiration_date: stamped_expiry);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == RenewalId);

        // the guard skips it: no new end-time is read for an activated renewal
        renewal.ActivationDate.Should().Be(stamped_activation);
        renewal.ExpirationDate.Should().Be(stamped_expiry);
    }

    [Fact]
    public async Task Run_WithoutAnyPendingRenewal_DoesNothing()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var before = renewal_repo.Data.Count;

        await sync.Run();

        renewal_repo.Data.Count.Should().Be(before);
    }

    /// <summary>
    /// Docs/39 D13-fallback: on RouterOS versions where the profile never leaves
    /// waiting, the earliest persisted session after purchase stamps activation.
    /// </summary>
    [Fact]
    public async Task Run_Fallback_UsesTheEarliestPostPurchaseSession_IncludingZeroTrafficRows()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        // User2 has no user-profile row in the router fixture: the end-time
        // read-back answers nothing — exactly the 7.20.6 shape
        var created = DateTime.Now.AddDays(-50);
        var connected_at = created.AddDays(1);
        await traffic_repo.Object.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = 2,
                NasId = 1,
                SessionId = "first-zero-traffic",
                StartSession = connected_at,
                DataIn = 0,
                DataOut = 0,
            },
            new TrafficDataEntity
            {
                VpnAccountId = 2,
                NasId = 1,
                SessionId = "later-reconnect",
                StartSession = created.AddDays(20),
                DataIn = 1,
                DataOut = 1,
            },
            new TrafficDataEntity
            {
                VpnAccountId = 2,
                NasId = 1,
                SessionId = "old-session",
                StartSession = created.AddDays(-1),
                DataIn = 5,
                DataOut = 5,
            },
        ]);

        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9002, created: created);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == 9002);

        renewal.ActivationDate.Should().Be(connected_at);
        renewal.ExpirationDate.Should().Be(connected_at.AddDays(30));
        renewal.ExpirationDate.Should().BeBefore(DateTime.Now,
            "an activation can be observed late even though the persisted first session is authoritative");
    }

    [Fact]
    public async Task Run_Fallback_LeavesThePendingDeadlineWhenThereIsNoPostPurchaseSession()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();
        var created = DateTime.Now;
        await traffic_repo.Object.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = 2,
                NasId = 1,
                SessionId = "old-session",
                StartSession = created.AddDays(-40),
                DataIn = 5,
                DataOut = 5,
            },
        ]);

        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9003, created: created);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == 9003);

        renewal.ActivationDate.Should().BeNull("the pending activation must wait for a NEW connection");
        renewal.ExpirationDate.Should().Be(DateTime.Now.Date.AddDays(14));
    }

    [Fact]
    public async Task Run_Fallback_AnAccountThatNeverConnected_StaysPending()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9004);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == 9004);

        renewal.ActivationDate.Should().BeNull();
        renewal.ExpirationDate.Should().Be(DateTime.Now.Date.AddDays(14));
    }

    /// <summary>
    /// Docs/50 D8 (fixed 2026-12-26): a pending first-auth HEAD stays the read-back candidate
    /// when a grant is queued behind it — the account's latest renewal is no longer the head.
    /// </summary>
    [Fact]
    public async Task Run_PendingHeadWithAQueuedGrantBehindIt_IsStillActivated()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        // User2 has no router row: the session fallback decides
        var created = DateTime.Now.AddDays(-3);
        var connected_at = created.AddDays(1);
        await traffic_repo.Object.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = 2,
                NasId = 1,
                SessionId = "queued-behind-head",
                StartSession = connected_at,
                DataIn = 1,
                DataOut = 1,
            },
        ]);

        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9010, created: created);
        renewal_repo.Data.Single(row => row.Id == 9010).State = RenewalState.Active;
        renewal_repo.Data.Add(new RenewalEntity
        {
            Id = 9011,
            VpnAccountId = 2,
            TimeLimitInDays = 30,
            State = RenewalState.Queued,
            Created = DateTime.Now.AddDays(-1),
        });

        await sync.Run();

        renewal_repo.Data.Single(row => row.Id == 9010).ActivationDate.Should().Be(connected_at,
            "the pending head is the candidate even though it is not the latest renewal");
    }

    /// <summary>
    /// Docs/50 D8 (fixed 2026-12-26): a QUEUED first-auth grant is never activated by the
    /// sessions of the grant ahead of it, even when it is the account's latest renewal.
    /// </summary>
    [Fact]
    public async Task Run_QueuedFirstAuthGrant_IsNeverActivatedByTheHeadSessions()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        var head_created = DateTime.Now.AddDays(-3);
        await traffic_repo.Object.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = 2,
                NasId = 1,
                SessionId = "head-session",
                StartSession = head_created.AddDays(1),
                DataIn = 1,
                DataOut = 1,
            },
        ]);

        renewal_repo.Data.Add(new RenewalEntity
        {
            Id = 9020,
            VpnAccountId = 2,
            TimeLimitInDays = 30,
            State = RenewalState.Active,
            Created = head_created,
        });
        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9021, created: DateTime.Now.AddDays(-2));
        renewal_repo.Data.Single(row => row.Id == 9021).State = RenewalState.Queued;

        await sync.Run();

        renewal_repo.Data.Single(row => row.Id == 9021).ActivationDate.Should().BeNull(
            "a queued grant has not reached the head, so the head's sessions are not its activation");
    }

    private static void SeedPendingRenewal(RenewalRepositoryMoq renewal_repo, DateTime? activation_date = null,
        DateTime? expiration_date = null, int account_id = AccountId, int id = RenewalId, DateTime? created = null)
    {
        renewal_repo.Data.Add(new RenewalEntity
        {
            Id = id,
            VpnAccountId = account_id,
            SimultaneousUser = 1,
            TimeLimitInDays = 30,
            TrafficLimit = Traffic25G,
            FirstAuth = true,
            ActivationDate = activation_date,
            Created = created ?? DateTime.Now,
            // Docs/39 D1: what the settlement wrote before the activation
            ExpirationDate = expiration_date ?? DateTime.Now.Date.AddDays(14),
        });
    }
}
