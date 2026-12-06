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
/// The hourly first-auth activation read-back (Docs/39 D7): the router's
/// user-profile end-time corrects a pending renewal once, and only once.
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

        SeedPendingRenewal(renewal_repo);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == RenewalId);

        // the fixture row (user User99, profile-…-fa) carries end-time = today+10d:
        // the deadline the settlement wrote is replaced by the router's answer
        renewal.ExpirationDate.Should().Be(DateTime.Now.Date.AddDays(10));
        renewal.ActivationDate.Should().Be(DateTime.Now.Date.AddDays(10).AddDays(-30));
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
    /// Docs/39 D7-fallback: on RouterOS versions where the profile never leaves
    /// waiting (the end-time read-back answers nothing — probed on 7.20.6), the
    /// panel's own session data stamps the activation.
    /// </summary>
    [Fact]
    public async Task Run_Fallback_ConnectionAfterThePurchase_StampsFromPlanState()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var plan_state_repo = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();

        // User2 has no user-profile row in the router fixture: the end-time
        // read-back answers nothing — exactly the 7.20.6 shape
        var connected_at = DateTime.Now.AddMinutes(5);
        plan_state_repo.Data[2].LastConnectTime = connected_at;

        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9002);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == 9002);

        renewal.ActivationDate.Should().Be(connected_at);
        renewal.ExpirationDate.Should().Be(connected_at.AddDays(30));
    }

    [Fact]
    public async Task Run_Fallback_AnOldSessionOfARevivedAccount_IsNotTheActivation()
    {
        using var scope = App.Services.CreateScope();
        var sync = scope.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var plan_state_repo = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();

        // a revival renewal (Docs/31 D3) on an account whose sessions predate
        // the purchase: the old connection is not the activation
        plan_state_repo.Data[2].LastConnectTime = DateTime.Now.AddDays(-40);

        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9003);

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
        var plan_state_repo = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();

        plan_state_repo.Data[2].LastConnectTime = null;

        SeedPendingRenewal(renewal_repo, account_id: 2, id: 9004);

        await sync.Run();

        var renewal = renewal_repo.Data.Single(row => row.Id == 9004);

        renewal.ActivationDate.Should().BeNull();
        renewal.ExpirationDate.Should().Be(DateTime.Now.Date.AddDays(14));
    }

    private static void SeedPendingRenewal(RenewalRepositoryMoq renewal_repo, DateTime? activation_date = null,
        DateTime? expiration_date = null, int account_id = AccountId, int id = RenewalId)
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
            // Docs/39 D1: what the settlement wrote before the activation
            ExpirationDate = expiration_date ?? DateTime.Now.Date.AddDays(14),
        });
    }
}
