using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockServerBridge;

namespace PhotonBypass.Test.Facts.Application;

public class PlanApplicationTest : UnitLevelServiceInitializer
{
    // fixtures keep the 1:1:1 mapping panel-user id == vpn-account id == plan id

    [Fact]
    public async Task GetPlanState_UnknownAccount()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        var func = () => plan_app.GetPlanState(12345);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task GetRealms_CarriesTheCustomerFacingTitle_AndFallsBackToName()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        var choices = (await plan_app.GetRealms()).Data!.ToDictionary(choice => choice.Id);

        // only realms with an active NAS server are offered
        Assert.Equal([1, 3, 4], choices.Keys.Order().ToArray());

        // a titled realm shows its Title next to the system identifier
        Assert.Equal("Realm-LO-1", choices[1].Name);
        Assert.Equal("سرور تست ۱", choices[1].Title);

        // an untitled realm keeps showing its Name
        Assert.Equal("Realm-LO-3", choices[3].Title);
        Assert.Equal("Realm-LO-4", choices[4].Title);

        Assert.All(choices.Values, choice => Assert.True(choice.IsSelectable));
    }

    [Fact]
    public async Task Renewal_SuspendedVpnAccount_IsRefusedWithFriendlyMessage()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        // D-A: a VPN-suspended account keeps portal access but renewal is
        // blocked until a manager reactivates it (Docs/22 D12: per account)
        vpn_account_moq.Data.First(account => account.Username == "User2").Status = VpnAccountStatus.Suspended;

        job_context.InjectJobContext(99, "User99", "User2");

        LegacyInvoice(scope.ServiceProvider, 7003, 99, "User2t|1u|30d|25g", price: 130);

        (await Assert.ThrowsAsync<UserException>(() => plan_app.SettlePurchase(99, null, "User2t|1u|30d|25g", 7003)))
            .UserMessage.Should().Contain("سرویس VPN شما توسط مدیریت غیرفعال است");

        Assert.Equal(VpnAccountStatus.Suspended, vpn_account_moq.Data.First(account => account.Username == "User2").Status);
    }

    /// <summary>An invoice issued before the quote snapshot: limits in the action tokens.</summary>
    private static void LegacyInvoice(IServiceProvider provider, int code, int user_id, string action, int price)
    {
        provider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = code,
            UserId = user_id,
            Kind = InvoiceKind.Plan,
            Title = "50 گیگی و 30 روزه و 3 کاربره",
            TotalPrice = price,
            Payable = price,
            Action = action,
        });
    }

    [Fact]
    public async Task GetPlanState_DeactivatedAccount_StillReads()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        // Docs/31 D3: a Deactivated account keeps its plan state readable —
        // the revival renewal starts from it
        var plan_state = await plan_app.GetPlanState(7);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Null(plan_state.Data.SimultaneousUserCount);
        Assert.Null(plan_state.Data.RemainsTitle);
        Assert.Null(plan_state.Data.RemainsTimePercent);
        Assert.Null(plan_state.Data.RemainsTrafficPercent);
    }

    [Fact]
    public async Task GetPlanState_WithoutPlan()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        var plan_state = await plan_app.GetPlanState(6);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Null(plan_state.Data.SimultaneousUserCount);
        Assert.Null(plan_state.Data.RemainsTitle);
        Assert.Null(plan_state.Data.RemainsTimePercent);
        Assert.Null(plan_state.Data.RemainsTrafficPercent);
    }

    [Fact]
    public async Task GetPlanState_User2()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var plan_state = await plan_app.GetPlanState(2);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Equal(1, plan_state.Data.SimultaneousUserCount);
        Assert.Null(plan_state.Data.RemainsTitle);
        Assert.Null(plan_state.Data.RemainsTrafficPercent);
        Assert.Null(plan_state.Data.RemainsTimePercent);
    }

    [Fact]
    public async Task GetPlanState_User1()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var plan_state = await plan_app.GetPlanState(99);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Equal(1, plan_state.Data.SimultaneousUserCount);
        // Docs/50 D3: the current grant's own percent — remaining over its
        // allowance; the fixture account has no recorded usage, so the grant
        // reads full. Time: 111 of the [now-9, now+111] window = 92.5%.
        Assert.Equal(100, plan_state.Data.RemainsTrafficPercent);
        Assert.Equal(92, plan_state.Data.RemainsTimePercent); // real value is 92.5%
    }

    [Fact]
    public async Task GetPlanState_MigratedXuiRenewal_UsesSeededUsageBeforeFirstPoll()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var plan_state = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>().Data[3];
        var renewal_repo = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var server_repo = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var traffic_limit = 25 * StaticValues.BytesInGigLong;
        var traffic_used = 5 * StaticValues.BytesInGigLong;
        var expiration = DateTime.Now.AddDays(20);

        server_repo.Setup(repository => repository.GetAllActiveRadius())
            .ReturnsAsync([
                new ServerEntity
                {
                    Id = 50,
                    IsActive = true,
                    RealmId = 3,
                    Name = "XuiServer",
                    Features = ServerFeature.Xui | ServerFeature.V2ray,
                },
            ]);
        server_repo.Setup(repository => repository.GetActiveRadiusInRealmOrAll(It.IsAny<int?>()))
            .Returns<int?>(realm_id => Task.FromResult<List<ServerEntity>>(
                realm_id == 3
                    ? [
                        new ServerEntity
                        {
                            Id = 50,
                            IsActive = true,
                            RealmId = 3,
                            Name = "XuiServer",
                            Features = ServerFeature.Xui | ServerFeature.V2ray,
                        },
                    ]
                    : []));

        renewal_repo.Data.RemoveAll(renewal => renewal.VpnAccountId == 3);
        renewal_repo.Data.Add(new RenewalEntity
        {
            Id = 901,
            VpnAccountId = 3,
            TrafficLimit = traffic_limit,
            TimeLimitInDays = 30,
            CumulativeTrafficLeft = traffic_limit,
            TrafficUsed = traffic_used,
            LastSeenCounter = traffic_used,
            LastPollTime = null,
            ExpirationDate = expiration,
            // Docs/50 D3: the grant's own window [created, expiry] is the time
            // percent basis — a 30-day window with 20 left
            Created = DateTime.Now.AddDays(-10),
        });

        plan_state.TrafficLimit = traffic_limit;
        plan_state.TimeLimitInDays = 30;
        plan_state.TrafficLeft = traffic_limit;
        plan_state.TrafficUsed = 0;
        plan_state.ExpirationDate = DateTime.Now.AddDays(-5);

        var result = await plan_app.GetPlanState(3);

        result.Data!.RemainsTrafficPercent.Should().Be(80);
        result.Data.RemainsTimePercent.Should().BeInRange(66, 67);
    }

    [Fact]
    public async Task GetPlanInfo_UnknownAccount()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        var func = () => plan_app.GetPlanInfo(12345);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task GetPlanInfo_DeactivatedAccount_StillReads()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        // Docs/31 D3: the renewal form loads plan-info of the selected
        // account — a Deactivated one must answer, not throw
        var plan_state = await plan_app.GetPlanInfo(7);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Equal("InactiveUser7", plan_state.Data.Target);
        Assert.Equal(7, plan_state.Data.AccountId);
        Assert.Null(plan_state.Data.SimultaneousUserCount);
        Assert.Null(plan_state.Data.Days);
        Assert.Null(plan_state.Data.Gigabytes);
    }

    [Fact]
    public async Task GetPlanInfo_WithoutPlan()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        var plan_state = await plan_app.GetPlanInfo(6);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Equal("User6", plan_state.Data.Target);
        Assert.Equal(6, plan_state.Data.AccountId);
        Assert.Equal(1, plan_state.Data.RealmId);
        Assert.False(plan_state.Data.RequiresRealmChoice);
        Assert.Null(plan_state.Data.SimultaneousUserCount);
        Assert.Null(plan_state.Data.Days);
        Assert.Null(plan_state.Data.Gigabytes);
        Assert.Null(plan_state.Data.Bandwidth);
        Assert.Null(plan_state.Data.Kind);
        Assert.Null(plan_state.Data.SupportsOvpnCert);
        Assert.Null(plan_state.Data.SupportsPasswordChange);
        Assert.Null(plan_state.Data.SupportsCredentialRotation);
    }

    [Fact]
    public async Task GetPlanInfo_User1()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var plan_state_moq = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();

        // Docs/36: the account's current rate limit becomes the bandwidth
        // axis default of the renewal form
        plan_state_moq.Data[99].RateLimitInMeg = 40;

        var plan_state = await plan_app.GetPlanInfo(99);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Equal(1, plan_state.Data.SimultaneousUserCount);
        Assert.Equal(120, plan_state.Data.Days);
        Assert.Equal(1, plan_state.Data.Gigabytes);
        Assert.Equal(40, plan_state.Data.Bandwidth);
        Assert.Equal("usermanager", plan_state.Data.Kind);
        Assert.True(plan_state.Data.SupportsOvpnCert);
        Assert.True(plan_state.Data.SupportsPasswordChange);
        Assert.False(plan_state.Data.SupportsCredentialRotation);
    }

    [Fact]
    public async Task GetPlanInfo_StaleAccount_RequiresRealmChoice()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        // User3 last connected exactly one day beyond the 7-day window
        var plan_state = await plan_app.GetPlanInfo(3);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.True(plan_state.Data.RequiresRealmChoice);
    }

    [Fact]
    public async Task GetPlanInfo_XuiRealm_ReportsCredentialRotationInsteadOfPasswordChange()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetActiveRadiusInRealmOrAll(1))
            .ReturnsAsync([new ServerEntity
            {
                Id = 21,
                IsActive = true,
                RealmId = 1,
                Name = "XuiServer",
                IpAddress = "10.0.1.21",
                DomainName = "srv21.photon-bypass.com",
                Features = ServerFeature.Xui | ServerFeature.V2ray,
            }]);

        // User2's VPN account lives on realm 1
        var plan_state = await plan_app.GetPlanInfo(2);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Equal(1, plan_state.Data.RealmId);
        Assert.Equal("xui", plan_state.Data.Kind);
        Assert.False(plan_state.Data.SupportsPasswordChange);
        Assert.True(plan_state.Data.SupportsCredentialRotation);
    }

    [Fact]
    public async Task GetPlanInfo_RealmWithoutRadius_ReportsNoKindAndNoPasswordChange()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        // mock the account realm with a NAS but no radius server
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        server_moq
            .Setup(x => x.GetActiveRadiusInRealmOrAll(1))
            .ReturnsAsync([]);

        var plan_state = await plan_app.GetPlanInfo(2);

        Assert.NotNull(plan_state);
        Assert.Equal(2, plan_state.Code / 100);
        Assert.NotNull(plan_state.Data);
        Assert.Null(plan_state.Data.Kind);
        Assert.True(plan_state.Data.SupportsOvpnCert);
        Assert.False(plan_state.Data.SupportsPasswordChange);
    }

    [Fact]
    public async Task Plans_CarriesTheAxisBoundsForTheForm()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        job_context.InjectJobContext(2, "User2", "User2");

        var result = await plan_app.Plans(2, realm_id: null);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        var plan = Assert.Single(result.Data);
        Assert.Equal(1, plan.Id);
        // the seed website plan constrains traffic and connections; days stay
        // open (Docs/34 D1): the form disables that menu
        Assert.Null(plan.DaysBase);
        Assert.Null(plan.DaysCeiling);
        Assert.Equal(25 * StaticValues.BytesInGigLong, plan.TrafficBaseBytes);
        Assert.Equal(300 * StaticValues.BytesInGigLong, plan.TrafficCeilingBytes);
        Assert.Equal(1, plan.ConnectionsBase);
        Assert.Equal(8, plan.ConnectionsCeiling);
        Assert.Null(plan.BandwidthBase);
        Assert.Null(plan.BandwidthCeiling);
    }

    [Fact]
    public async Task Plans_TheAccountRealmFiltersRealmBoundPlans()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plans_moq = scope.ServiceProvider.GetRequiredService<PricingPlanRepositoryMoq>();

        plans_moq.Data.Add(new PricingPlanEntity
        {
            Id = 20,
            GroupId = 1,
            Name = "realm3-only",
            Title = "سرور سه",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            ConnectionsBase = 1,
            ConnectionsCeiling = 4,
        });
        plans_moq.Realms[20] = [3];

        job_context.InjectJobContext(2, "User2", "User2");

        // account 2 lives on realm 1: the realm-bound plan is not offered
        // there, with or without an explicit re-pick
        Assert.Single((await plan_app.Plans(2, realm_id: null)).Data!);
        Assert.Single((await plan_app.Plans(2, realm_id: 1)).Data!);

        // a stale re-pick to realm 3 offers it next to the realm-less seed
        Assert.Equal(2, (await plan_app.Plans(2, realm_id: 3)).Data!.Count);
    }

    [Fact]
    public async Task Plans_WithoutAccount_UsesTheGivenRealmAndTargetOwner()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        // first purchase for the acting user themself (Docs/22 D9)
        job_context.InjectJobContext(10, "User10", "User10");

        var self = await plan_app.Plans(account_id: null, realm_id: 1);

        Assert.Equal(2, self.Code / 100);
        Assert.Single(self.Data!);

        // an admin prices the on-behalf owner's group (Docs/29)
        job_context.InjectJobContext(99, "User99", "User3");

        var on_behalf = await plan_app.Plans(account_id: null, realm_id: 3, target: "User3");

        Assert.Equal(2, on_behalf.Code / 100);
        Assert.Single(on_behalf.Data!);
    }

    [Fact]
    public async Task Plans_DependentSelfUser_IsForbidden()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        job_context.InjectJobContext(11, "DependentUser11", "DependentUser11");

        // same self-service matrix as the purchase itself (Docs/20 D6)
        var func = () => plan_app.Plans(account_id: null, realm_id: 1);

        (await func.Should().ThrowAsync<UserException>())
            .Which.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task Estimate_StaleAccount_UsesTheRepickedRealm()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        // User3 is stale on realm 3 (D6); the re-pick moves the quote to the
        // chosen realm: its realm-bound plan is not offered there, the
        // other realm's plan is (Docs/34 D3)
        AddRealmBoundPlan(scope.ServiceProvider, 20, 3);
        AddRealmBoundPlan(scope.ServiceProvider, 21, 1);

        job_context.InjectJobContext(3, "User3", "User3");

        var estimate = await plan_app.Estimate(account_id: 3, realm_id: 1, plan_id: 21, users: 2);

        Assert.Equal(2, estimate.Code / 100);
        Assert.NotNull(estimate.Data);
        // website formula: no traffic sent (open axis), 2 users
        Assert.Equal(80_000, estimate.Data.Price);

        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.Estimate(account_id: 3, realm_id: 1, plan_id: 20, users: 2)))
            .UserMessage.Should().Contain("این پلن برای این خرید در دسترس نیست");
    }

    [Fact]
    public async Task Estimate_NonStaleAccount_DropsTheSentRealm()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        AddRealmBoundPlan(scope.ServiceProvider, 21, 1);

        // account 2 is fresh on realm 1: the sent realm 3 is dropped — the
        // settlement ignores it there too, so the quote must not use it
        job_context.InjectJobContext(2, "User2", "User2");

        var estimate = await plan_app.Estimate(account_id: 2, realm_id: 3, plan_id: 21, users: 2);

        Assert.Equal(2, estimate.Code / 100);
        Assert.NotNull(estimate.Data);
    }

    [Fact]
    public async Task Estimate_WithoutAccount_QuotesTheNewAccountPath()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        // first purchase (Docs/22 D9): realm + axes, no account yet —
        // the acting user needs the AccountCreator level (Docs/40 D5)
        job_context.InjectJobContext(10, "User10", "User10");
        scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>().Data["User10"].Type = PanelUserType.AccountCreator;

        var estimate = await plan_app.Estimate(account_id: null, realm_id: 1, users: 2, days: 30, gigabytes: 50);

        Assert.Equal(2, estimate.Code / 100);
        Assert.NotNull(estimate.Data);
        // the website formula: 60 + 2*10 + 2*50, in Toman (Docs/35)
        Assert.Equal(180_000, estimate.Data.Price);
        Assert.Equal(2, estimate.Data.SimultaneousUserCount);
        Assert.Equal(50, estimate.Data.Gigabytes);

        // an account-less estimate without a realm is refused
        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.Estimate(account_id: null, realm_id: null, users: 2, days: 30, gigabytes: 50)))
            .UserMessage.Should().Contain("انتخاب سرور");
    }

    [Fact]
    public async Task Renewal_NonStaleAccount_DropsTheSentRealm()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        var result = await plan_app.Renewal(2, 2, 120, 25, realm_id: 3);

        Assert.Equal(2, result.Code / 100);

        // the realm token is routing (Docs/29): a fresh account never moves,
        // so the dropped realm never reaches the action either
        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);
        Assert.Equal("User2t", invoice.Action);
    }

    /// <summary>
    /// Docs/50 D9: the queue cap — a purchase behind a full queue (the default
    /// <c>MaxQueuedGrants</c> of 3) is refused at issue with a friendly message.
    /// </summary>
    [Fact]
    public async Task Renewal_FullQueue_IsRefusedWithTheCapMessage()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        // a live legacy head (the fixture row 50) plus a full sequential queue
        renewal_moq.Data.AddRange(Enumerable.Range(1, 3).Select(i => new RenewalEntity
        {
            Id = 900 + i,
            VpnAccountId = 2,
            State = RenewalState.Queued,
            SimultaneousUser = 1,
            TimeLimitInDays = 30,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            WalletDebit = 90100 + i,
            Created = DateTime.Now,
        }));

        (await Assert.ThrowsAsync<UserException>(() => plan_app.Renewal(2, 2, 120, 25, realm_id: null)))
            .UserMessage.Should().Contain("صف پلن");

        Assert.Empty(invoice_moq.Data.Where(invoice => invoice.VpnAccountId == 2));
    }

    /// <summary>
    /// Docs/50 D8 lifts the Docs/39 D5 refusal: a purchase on a pending first-auth
    /// activation is no longer refused — it queues behind the waiting grant.
    /// </summary>
    [Fact]
    public async Task Renewal_PendingActivation_QueuesBehindIt()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var plan_state_moq = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        // the waiting first-auth head: its deadline runs (Docs/39 D1), the new
        // purchase must queue instead of the old «پلن شما هنوز شروع نشده» refusal
        renewal_moq.Setup(repo => repo.GetTimelineByAccount(2))
            .ReturnsAsync([new RenewalEntity
            {
                Id = 900,
                VpnAccountId = 2,
                SimultaneousUser = 1,
                TimeLimitInDays = 30,
                TrafficLimit = 25 * StaticValues.BytesInGigLong,
                FirstAuth = true,
                ExpirationDate = DateTime.Now.AddDays(14),
                WalletDebit = 90001,
                Created = DateTime.Now.AddDays(-2),
            }]);

        plan_state_moq.Setup(repo => repo.GetPlanState(2))
            .ReturnsAsync(new PlanStateEntity
            {
                Id = 2,
                Username = "User2",
                Status = VpnAccountStatus.Active,
                SimultaneousUser = 1,
                RealmId = 1,
                TrafficLimit = 25 * StaticValues.BytesInGigLong,
                TimeLimitInDays = 30,
                FirstAuth = true,
                ExpirationDate = DateTime.Now.AddDays(14),
                TrafficLeft = 25 * StaticValues.BytesInGigLong,
            });

        var result = await plan_app.Renewal(2, 2, 120, 25, realm_id: null);

        Assert.Equal(2, result.Code / 100);
    }

    /// <summary>
    /// Docs/50 D3: the dashboard describes the CURRENT grant and a queue summary — the
    /// queued count, their total days and traffic, and the queue's end as an upper bound.
    /// </summary>
    [Fact]
    public async Task GetPlanState_WithQueue_ShowsTheQueueSummary()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var plan_state_moq = scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>();

        var head_end = DateTime.Now.AddDays(30);
        var gig = StaticValues.BytesInGigLong;

        renewal_moq.Setup(repo => repo.GetTimelineByAccount(2))
            .ReturnsAsync(
            [
                new RenewalEntity
                {
                    Id = 900,
                    VpnAccountId = 2,
                    SimultaneousUser = 1,
                    TimeLimitInDays = 120,
                    TrafficLimit = 25 * gig,
                    ExpirationDate = head_end,
                    CumulativeTrafficLeft = 90 * gig,
                    WalletDebit = 90001,
                    Created = DateTime.Now.AddDays(-90),
                },
                new RenewalEntity
                {
                    Id = 901,
                    VpnAccountId = 2,
                    State = RenewalState.Queued,
                    SimultaneousUser = 2,
                    TimeLimitInDays = 30,
                    TrafficLimit = 50 * gig,
                    WalletDebit = 90101,
                    Created = DateTime.Now,
                },
                new RenewalEntity
                {
                    Id = 902,
                    VpnAccountId = 2,
                    State = RenewalState.Queued,
                    SimultaneousUser = 1,
                    TimeLimitInDays = 45,
                    TrafficLimit = 20 * gig,
                    WalletDebit = 90102,
                    Created = DateTime.Now,
                },
            ]);

        // the merged remaining covers the whole queue: 20 GB of the head plus
        // the queued grants' 70 GB (the projection semantics of phase 5)
        plan_state_moq.Setup(repo => repo.GetPlanState(2))
            .ReturnsAsync(new PlanStateEntity
            {
                Id = 2,
                Username = "User2",
                Status = VpnAccountStatus.Active,
                SimultaneousUser = 1,
                RealmId = 1,
                TrafficLimit = 25 * gig,
                TimeLimitInDays = 120,
                ExpirationDate = head_end,
                TrafficLeft = 90 * gig,
            });

        var result = await plan_app.GetPlanState(2);

        Assert.Equal(2, result.Code / 100);

        // the current grant: its own remaining (20 of its 20 GB allowance) and count
        Assert.Equal(1, result.Data!.SimultaneousUserCount);
        Assert.Equal(100, result.Data.RemainsTrafficPercent);
        // the time window [now-90, now+30] — a quarter left
        Assert.InRange(result.Data.RemainsTimePercent!.Value, 24, 26);

        // the queue summary (D3): the count, the days, the traffic, the upper bound
        result.Data.QueueTitle.Should().Contain("2 پلن در صف");
        result.Data.QueueTitle.Should().Contain("75 روز");
        result.Data.QueueTitle.Should().Contain("70 گیگابایت");
        result.Data.QueueTitle.Should().Contain("حداکثر تا");
    }

    [Fact]
    public async Task Renewal_StaleRepickRealmNotSelectable_IsRefusedAtIssue()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        // User3 is stale; realm 2 has no free capacity (only 1, 3, 4 are
        // selectable). The refusal must happen at issue time — like
        // NewAccount — not after the money arrived (Docs/34 D3)
        wallet_moq.Data[3] = [];
        job_context.InjectJobContext(3, "User3", "User3");

        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.Renewal(3, 2, 120, 25, realm_id: 2)))
            .UserMessage.Should().Contain("قابل انتخاب نیست");

        Assert.Empty(invoice_moq.Data);
    }

    /// <summary>A sibling of the seed plan bound to one realm (Docs/29 SQL realm filter).</summary>
    private static void AddRealmBoundPlan(IServiceProvider provider, int id, int realm)
    {
        var plans_moq = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        plans_moq.Data.Add(new PricingPlanEntity
        {
            Id = id,
            GroupId = 1,
            Name = $"realm{realm}-only",
            Title = $"سرور {realm}",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            ConnectionsBase = 1,
            ConnectionsCeiling = 8,
        });
        plans_moq.Realms[id] = [realm];
    }

    private const int BurstPlanId = 31;

    /// <summary>
    /// A burst plan (Docs/37 D2): the picker takes the base (4 or 8), the
    /// burst is decided by the calculator alone — never a form input.
    /// </summary>
    private static void AddBurstPlan(IServiceProvider provider)
    {
        provider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Add(new PricingPlanEntity
        {
            Id = BurstPlanId,
            GroupId = 1,
            Name = "burst-4to8",
            Title = "باندی burst",
            Description = "",
            CalculatorCode = """
                using PhotonBypass.Domain.Plan;

                public class Calculator : IPlanCalculator
                {
                    public PlanQuote Compute(PlanCalcInput input)
                    {
                        return new PlanQuote
                        {
                            Price = 120_000,
                            Days = 30,
                            TrafficBytes = null,
                            Connections = (byte?)input.Users,
                            Bandwidth = input.Bandwidth,
                            BandwidthBurst = 8,
                        };
                    }
                }
                """,
            BandwidthBase = 4,
            BandwidthCeiling = 8,
        });
    }

    [Fact]
    public async Task Renewal_BurstPlan_CarriesTheBurstThroughTheQuoteToTheRenewal()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var billing_app = provider.GetRequiredService<IBillingApplication>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var invoice_moq = provider.GetRequiredService<InvoiceRepositoryMoq>();
        var renewal_moq = provider.GetRequiredService<RenewalRepositoryMoq>();

        AddBurstPlan(provider);

        job_context.InjectJobContext(2, "User2", "User2");

        // a Toman-scale wallet covering the burst plan price (Docs/35)
        wallet_moq.Data[2] =
        [
            new WalletEntity
            {
                Id = 904,
                UserId = 2,
                Amount = 1_500_000,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        // the picker chose the 4M base; the calculator alone decides the 8M
        // burst (D2) — the form never sent one
        var result = await plan_app.Renewal(2, users: 1, days: 30, gigabytes: null, realm_id: null,
            bandwidth: 4, plan_id: BurstPlanId);

        Assert.Equal(2, result.Code / 100);

        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);
        Assert.Equal(BurstPlanId, invoice.PlanId);
        Assert.Equal(4, invoice.QuoteBandwidth);
        Assert.Equal(8, invoice.QuoteBandwidthBurst);

        // the wallet settlement reads the invoice as its owner (the renewal
        // had pointed the context at the VPN account)
        job_context.InjectJobContext(2, "User2", "User2");

        await billing_app.SettleWallet(invoice.Code);

        // the settlement writes the frozen quote, never a fresh one
        var renewal = renewal_moq.Data.MaxBy(r => r.Id)!;

        Assert.Equal(4, renewal.RateLimitInMeg);
        Assert.Equal(8, renewal.RateLimitBurstInMeg);
    }

    [Fact]
    public async Task Renewal_UnknownAccount()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        job_context.InjectJobContext(12345, "UnknownUser", "UnknownUser");

        var func = () => plan_app.Renewal(12345, 2, 10, 20, null);
        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Renewal_DeactivatedAccount_IsAcceptedAndGatedByTheStaleRealmRule()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();

        // Docs/31 D3: a Deactivated account is no longer refused at issuance.
        // User4's plan ran out 40 idle days ago (stale), so the realm choice
        // is the gate the request hits next — not the account status
        vpn_account_moq.Data.First(account => account.Username == "User4").Status = VpnAccountStatus.Deactivated;

        wallet_moq.Data[4] = [];
        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => plan_app.Renewal(4, 2, 120, 25, null)))
            .UserMessage.Should().Contain("سرور");
    }

    [Fact]
    public async Task Renewal_StaleAccountWithoutRealmChoice_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        // D11 gates the purchase before the stale probe: a debt-free balance
        // lets the request reach the realm check (User3 last connected one day
        // beyond the 7-day window, D6)
        wallet_moq.Data[3] = [];

        job_context.InjectJobContext(3, "User3", "User3");

        var func = () => plan_app.Renewal(3, 2, 120, 25, null);

        (await func.Should().ThrowAsync<UserException>())
            .Which.UserMessage.Should().Contain("سرور");
    }

    [Fact]
    public async Task Renewal()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        job_context.InjectJobContext(2, "User2", "User2");

        var estimate = await plan_app.Estimate(account_id: 2, users: 2, days: 120, gigabytes: 25);

        Assert.NotNull(estimate);

        var result = await plan_app.Renewal(2, 2, 120, 25, null);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal(1500, result.Data.CurrentPrice);
        Assert.NotNull(result.Data.InvoiceCode);
    }

    [Fact]
    public async Task Renewal_SendsConfirmationEmailToThePlanOwner()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        // replay path: manager 99 pays, the confirmation goes to plan owner User2
        job_context.InjectJobContext(99, "User99", "User2");

        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 902,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        EmailMessage? sent = null;
        scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>().OnSend += mail => sent = mail;

        // 2u/25G prices as 60 + 20 + 50 on the website formula
        LegacyInvoice(scope.ServiceProvider, 7010, 99, "User2t|2u|120d|25g", price: 130);

        var result = await plan_app.SettlePurchase(99, 1, "User2t|2u|120d|25g", 7010);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        // the confirmation goes to the plan owner's validated address,
        // not to the payer
        sent.Should().NotBeNull();
        sent!.ToAddress.Should().Be("user2@gmail.com");
        sent.Subject.Should().Contain("تمدید");
        sent.HtmlBody.Should().Contain("25 گیگی");
        sent.PlainTextBody.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Renewal_EmailFailure_DoesNotFailTheCommittedRenewal()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User2");

        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 902,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>().OnSend +=
            _ => throw new InvalidOperationException("smtp unavailable");

        LegacyInvoice(scope.ServiceProvider, 7010, 99, "User2t|2u|120d|25g", price: 130);

        var result = await plan_app.SettlePurchase(99, 1, "User2t|2u|120d|25g", 7010);

        // the plan is committed and the money is gone: a failed email must
        // not turn the settled renewal into an error
        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
    }

    [Fact]
    public async Task Renewal_EmptyMoney()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        // an empty wallet (exactly at the floor 0) still issues an invoice with
        // the full payable — only a balance below the threshold is refused (D11)
        wallet_moq.Data[3] = [];

        // User3 is stale (D6): the realm re-pick travels with the invoice
        job_context.InjectJobContext(3, "User3", "User3");

        var estimate = await plan_app.Estimate(account_id: 3, users: 2, days: 120, gigabytes: 25);

        Assert.NotNull(estimate);

        var result = await plan_app.Renewal(3, 2, 120, 25, 1);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal(0, result.Data.CurrentPrice);
        Assert.NotNull(result.Data.InvoiceCode);
    }

    [Fact]
    public async Task Renewal_DependentSelfUser_IsForbidden()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        job_context.InjectJobContext(11, "DependentUser11", "DependentUser11");

        var func = () => plan_app.Renewal(11, 2, 120, 25, null);

        (await func.Should().ThrowAsync<UserException>())
            .Which.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task Estimate_DependentSelfUser_IsForbidden()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        job_context.InjectJobContext(11, "DependentUser11", "DependentUser11");

        var func = () => plan_app.Estimate(account_id: 11, users: 2, days: 120, gigabytes: 25);

        (await func.Should().ThrowAsync<UserException>())
            .Which.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task Renewal_OnBehalf_IssuesInvoiceAndReadsBalanceOnPayer()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User2");

        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 901,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        var estimate = (await plan_app.Estimate(account_id: 2, users: 2, days: 120, gigabytes: 25)).Data!;

        var result = await plan_app.Renewal(2, 2, 120, 25, null);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal(1500, result.Data.CurrentPrice);
        Assert.NotNull(result.Data.InvoiceCode);

        // D4: the invoice belongs to the paying manager and the action only
        // routes to the target (Docs/29); the limits are the quote snapshot
        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data.InvoiceCode);
        Assert.Equal(99, invoice.UserId);
        Assert.Equal(2, invoice.VpnAccountId);
        Assert.Equal("User2t", invoice.Action);
        Assert.Equal("User99", result.Data.Payer);
        Assert.Equal(1, invoice.PlanId);
        Assert.Equal((byte?)2, invoice.QuoteUsers);
        Assert.Equal((short?)70, invoice.QuoteDays);
        Assert.Equal(25 * StaticValues.BytesInGigLong, invoice.QuoteTraffic);
        Assert.Null(invoice.QuoteBandwidth);
        // the acting manager issued the invoice and pays it themself
        Assert.Equal(99, invoice.ActorId);

        Assert.Equal(estimate.Price, invoice.TotalPrice);
    }

    [Fact]
    public async Task Renewal_AdminOnBehalf_AnOwnerlessTarget_PaysFromTheTargetWallet()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var invoice_moq = provider.GetRequiredService<InvoiceRepositoryMoq>();

        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User2");

        var result = await plan_app.Renewal(2, 2, 120, 25, null);

        // Docs/40 D3: an admin's renewal of an ownerless target (the mock's
        // User2 is a Customer) is paid from the target's wallet; the admin
        // stays on the invoice as the actor
        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);

        Assert.Equal(2, invoice.UserId);
        Assert.Equal(99, invoice.ActorId);
        Assert.Equal("User2", result.Data.Payer);
        Assert.Equal(1500, result.Data.CurrentPrice);
        wallet_moq.Data[2].Should().NotContain(row => row.Direction == BalanceDirection.Debit);
    }

    [Fact]
    public async Task Renewal_AdminOnBehalf_ADependentWithManager_PaysFromTheManagerWallet()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var invoice_moq = provider.GetRequiredService<InvoiceRepositoryMoq>();

        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager;

        // the paying manager must sit at or above its group floor (D11)
        wallet_moq.Data[5] =
        [
            new WalletEntity { Id = 50, UserId = 5, Amount = 100_000, Direction = BalanceDirection.Credit, Status = BalanceStatus.Completed, Description = "test" },
        ];

        // User6 (account 6) is a dependent of manager User5
        job_context.InjectJobContext(99, "User99", "User6");

        var result = await plan_app.Renewal(6, 2, 120, 25, null);

        // Docs/40 D3: the manager's wallet pays — the acting admin stays the actor
        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);

        Assert.Equal(5, invoice.UserId);
        Assert.Equal(99, invoice.ActorId);
        Assert.Equal("User5", result.Data.Payer);
    }

    [Fact]
    public async Task Renewal_AdminOnBehalf_ADependentWithInactiveManager_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();

        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User5"].Status = PanelUserStatus.Deactivated;
        job_context.InjectJobContext(99, "User99", "User6");

        (await Assert.ThrowsAsync<UserException>(() => plan_app.Renewal(6, 2, 120, 25, null)))
            .UserMessage.Should().Contain("مدیر این کاربر");
    }

    [Fact]
    public async Task Renewal_AdminForTheirOwnAccount_PaysFromTheirOwnWallet()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var invoice_moq = provider.GetRequiredService<InvoiceRepositoryMoq>();

        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User2"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(2, "User2", "User2");

        var result = await plan_app.Renewal(2, 2, 120, 25, null);

        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);

        Assert.Equal(2, invoice.UserId);
        Assert.Equal("User2", result.Data.Payer);
    }

    [Fact]
    public async Task Renewal_UnlimitedConnections_TheInvoiceTitleSaysUnlimited()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var invoice_moq = provider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        // a plan that leaves the connection axis open: the calculator decides,
        // and its null must read as "unlimited" on the invoice title — not 0
        provider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Add(new PricingPlanEntity
        {
            Id = 8,
            GroupId = 1,
            Name = "open-connections",
            Title = "اتصال نامحدود",
            Description = "",
            CalculatorCode = """
                using PhotonBypass.Domain.Plan;

                public class Calculator : IPlanCalculator
                {
                    public PlanQuote Compute(PlanCalcInput input)
                    {
                        return new PlanQuote { Price = 100, Days = 30, Connections = null, TrafficBytes = input.TrafficBytes, Bandwidth = null, BandwidthBurst = null };
                    }
                }
                """,
            TrafficBase = 25 * StaticValues.BytesInGigLong,
            TrafficCeiling = 300 * StaticValues.BytesInGigLong,
        });

        var result = await plan_app.Renewal(2, users: null, days: null, gigabytes: 25, realm_id: null, plan_id: 8);

        Assert.Equal(2, result.Code / 100);

        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);

        invoice.Title.Should().Contain("اتصال نامحدود");
        invoice.Title.Should().NotContain("0 کاربره");
        invoice.QuoteUsers.Should().BeNull();
    }

    [Fact]
    public async Task SettlePurchase_OnBehalf_RecordsTheAdminActorInTheHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();

        // replay path: the target user pays what the admin issued for them
        job_context.InjectJobContext(2, "User2", "User2");

        provider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7009,
            UserId = 2,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "50 گیگی و 100 روزه و اتصال نامحدود",
            TotalPrice = 230,
            Payable = 230,
            Action = "User2t",
            PlanId = 1,
            QuoteUsers = null,
            QuoteDays = 100,
            QuoteTraffic = 50 * StaticValues.BytesInGigLong,
            QuoteBandwidth = 40,
            ActorId = 99,
        });

        var result = await plan_app.SettlePurchase(2, null, "User2t", 7009);

        Assert.Equal(2, result.Code / 100);

        // the admin who issued the invoice stays visible on the payer's
        // history rows (Docs/26 actor audit; the wallet row keeps ActorId)
        var history = provider.GetRequiredService<HistoryRepositoryMoq>().Data;

        history.Should().Contain(h =>
            h.Target == 2 && h.Title == "مالی" && h.Description == "از حساب کم شد (به درخواست User99).");
        history.Should().Contain(h =>
            h.Target == 2 && h.Description == "پلن تمدید شد (به درخواست User99).");
    }

    [Fact]
    public async Task SettlePurchase_InvalidAction()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        // these break in the parser, before the invoice is read
        var func = () => plan_app.SettlePurchase(2, 1, "", 7000);
        await func.Should().ThrowAsync<Exception>();

        func = () => plan_app.SettlePurchase(2, 1, "10u", 7000);
        await func.Should().ThrowAsync<Exception>();

        func = () => plan_app.SettlePurchase(2, 1, "20d", 7000);
        await func.Should().ThrowAsync<Exception>();

        func = () => plan_app.SettlePurchase(2, 1, "20g", 7000);
        await func.Should().ThrowAsync<Exception>();

        func = () => plan_app.SettlePurchase(2, 1, "10u|20d", 7000);
        await func.Should().ThrowAsync<Exception>();

        func = () => plan_app.SettlePurchase(2, 1, "10u|20g", 7000);
        await func.Should().ThrowAsync<Exception>();

        func = () => plan_app.SettlePurchase(2, 1, "10d|20g", 7000);
        await func.Should().ThrowAsync<Exception>();

        // Docs/29: a routing-only action is enough only for an invoice that
        // carries a quote — this one has neither
        LegacyInvoice(scope.ServiceProvider, 7004, 2, "User2t", price: 130);
        func = () => plan_app.SettlePurchase(2, 1, "User2t", 7004);
        await func.Should().ThrowAsync<Exception>();

        // and a settlement whose invoice cannot be read is refused outright
        func = () => plan_app.SettlePurchase(2, 1, "User2t", 7000);
        await func.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task SettlePurchase_QuotedInvoice_WritesTheQuoteNotTheActionTokens()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var renewal_moq = provider.GetRequiredService<RenewalRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        // issued by an admin for User2: the wallet is the user's, the actor stays on the row
        provider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7001,
            UserId = 2,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "50 گیگی و 100 روزه و اتصال نامحدود",
            TotalPrice = 230,
            Payable = 230,
            Action = "User2t",
            PlanId = 1,
            QuoteUsers = null,
            QuoteDays = 100,
            QuoteTraffic = 50 * StaticValues.BytesInGigLong,
            QuoteBandwidth = 40,
            QuoteBandwidthBurst = 80,
            ActorId = 99,
        });

        var result = await plan_app.SettlePurchase(2, null, "User2t", 7001);

        Assert.Equal(2, result.Code / 100);

        // the quote fixed at issue time: null means unlimited, the bandwidth
        // axes travel too, and nothing is computed again
        var renewal = renewal_moq.Data.MaxBy(r => r.Id)!;

        Assert.Null(renewal.SimultaneousUser);
        Assert.Equal((short?)100, renewal.TimeLimitInDays);
        Assert.Equal(50 * StaticValues.BytesInGigLong, renewal.TrafficLimit);
        Assert.Equal(40, renewal.RateLimitInMeg);
        Assert.Equal(80, renewal.RateLimitBurstInMeg);

        var debit = (await provider.GetRequiredService<IWalletRepository>().GetTransactions(2))
            .Single(w => w.InvoiceCode == 7001 && w.Direction == BalanceDirection.Debit);

        Assert.Equal(230, debit.Amount);
        Assert.Equal(99, debit.ActorId);
    }

    [Fact]
    public async Task SettlePurchase_LegacyInvoiceWithoutQuote_ReadsTheActionTokens()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        // replay path: manager 99 pays for target User2
        job_context.InjectJobContext(99, "User99", "User2");
        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 902,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        // an invoice issued before the quote snapshot: no PlanId, the limits in the action
        provider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7002,
            UserId = 99,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "50 گیگی و 30 روزه و 3 کاربره",
            TotalPrice = 300,
            Payable = 300,
            Action = "User2t|3u|30d|50g",
        });

        var result = await plan_app.SettlePurchase(99, null, "User2t|3u|30d|50g", 7002);

        Assert.Equal(2, result.Code / 100);

        var renewal = provider.GetRequiredService<RenewalRepositoryMoq>().Data.MaxBy(r => r.Id)!;

        Assert.Equal((byte?)3, renewal.SimultaneousUser);
        Assert.Equal((short?)30, renewal.TimeLimitInDays);
        Assert.Equal(50 * StaticValues.BytesInGigLong, renewal.TrafficLimit);
        Assert.Null(renewal.RateLimitInMeg);
        // the legacy action has no burst token (Docs/37 D1): pre-quote
        // invoices settle without one
        Assert.Null(renewal.RateLimitBurstInMeg);
        Assert.Contains(wallet_moq.Data[99], w => w.InvoiceCode == 7002 && w.Direction == BalanceDirection.Debit && w.Amount == 300);
    }

    [Fact]
    public async Task Renewal_Action()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User2");

        // replay path: account 99 pays for target User2 — a Toman-scale
        // wallet that covers the website plan price (Docs/35)
        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 902,
                UserId = 99,
                Amount = 1_500_000,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        var estimate = await plan_app.Estimate(account_id: 2, users: 5, days: 120, gigabytes: 75);

        Assert.NotNull(estimate);

        // the settlement debits what the invoice fixed at issue time — the
        // same price the live estimate quotes for this basket
        LegacyInvoice(scope.ServiceProvider, 7005, 99, "User2t|5u|120d|75g", price: estimate.Data!.Price);

        var result = await plan_app.SettlePurchase(99, 1, "User2t|5u|120d|75g", 7005);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal(1_500_000 - estimate.Data!.Price, result.Data.CurrentPrice);
        Assert.Null(result.Data.InvoiceCode);

        // D4: the debit leaves the payer wallet, the renewal lands on the target
        Assert.Contains(wallet_moq.Data[99], w =>
            w.Direction == BalanceDirection.Debit && w.Amount == estimate.Data!.Price);
        Assert.DoesNotContain(wallet_moq.Data[2], w => w.Direction == BalanceDirection.Debit);

        // a settlement the payer issued themself carries no actor note
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();
        history_moq.Data.Should().Contain(h =>
            h.Target == 99 && h.Title == "مالی" && h.Description == "از حساب کم شد.");
        history_moq.Data.Should().Contain(h =>
            h.Target == 2 && h.Description == "پلن تمدید شد.");

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == 2 && r.SimultaneousUser == 5);
        Assert.Equal(75, renewal.TrafficLimit / StaticValues.BytesInGigLong);
    }

    [Fact]
    public async Task Renewal_Action_InsufficientBalance()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        LegacyInvoice(scope.ServiceProvider, 7006, 99, "User3t|2u|120d|50g", price: 300);

        // payer (99) has no wallet at all: the money-need is judged on the payer
        var func = () => plan_app.SettlePurchase(99, 1, "User3t|2u|120d|50g", 7006);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Renewal_Action_PayerNotFound()
    {
        using var scope = App.Services.CreateScope();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        LegacyInvoice(scope.ServiceProvider, 7007, 2, "User2t|2u|120d|50g", price: 300);

        var func = () => plan_app.SettlePurchase(777, 1, "User2t|2u|120d|50g", 7007);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task NewAccount_IssuesInvoiceWithRealmAndSuggestedUsername()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        job_context.InjectJobContext(6, "User6", "User6");

        // Docs/40 D5: a first purchase needs an AccountCreator — the mock's
        // User6 is promoted to an ownerless one for this self-purchase
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        account_moq.Data["User6"].Owner = null;
        account_moq.Data["User6"].Type = PanelUserType.AccountCreator;

        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.RemoveAll(account => account.UserId == 6);

        // User6's seed wallet is below the floor: D11 refuses a purchase there
        wallet_moq.Data[6] = [];

        var result = await plan_app.NewAccount(username: null, realm_id: 1, users: 1, days: 30, gigabytes: 25);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.NotNull(result.Data.InvoiceCode);

        // D9: the new-account invoice carries the D3 suggestion (bare panel
        // username — User6 owns no VPN account yet) and the chosen realm; the
        // limits are the quote snapshot, not action tokens (Docs/29)
        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data.InvoiceCode);
        Assert.Equal(6, invoice.UserId);
        Assert.Null(invoice.VpnAccountId);
        Assert.Equal("n|User6t|User6o|1r", invoice.Action);
        Assert.Equal("User6", result.Data.Payer);
    }

    [Fact]
    public async Task NewAccount_RejectsForeignUsername()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        job_context.InjectJobContext(6, "User6", "User6");

        wallet_moq.Data[6] = [];

        // D3: the VPN username must start with the owner's panel username
        var func = () => plan_app.NewAccount(username: " somebody-else", realm_id: 1, users: 1, days: 30, gigabytes: 25);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task NewAccount_RejectsTakenUsername()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        job_context.InjectJobContext(6, "User6", "User6");

        // Docs/40 D5: a first purchase needs an AccountCreator
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        account_moq.Data["User6"].Owner = null;
        account_moq.Data["User6"].Type = PanelUserType.AccountCreator;

        wallet_moq.Data[6] = [];

        // User6 already owns the "User6" VPN username
        var func = () => plan_app.NewAccount(username: "User6", realm_id: 1, users: 1, days: 30, gigabytes: 25);

        (await func.Should().ThrowAsync<UserException>())
            .Which.HttpCode.Should().Be(409);
    }

    [Fact]
    public async Task NewAccount_DependentSelfUser_IsForbidden()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();

        job_context.InjectJobContext(11, "DependentUser11", "DependentUser11");

        var func = () => plan_app.NewAccount(username: "DependentUser11", realm_id: 1, users: 1, days: 30, gigabytes: 25);

        (await func.Should().ThrowAsync<UserException>())
            .Which.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task SettleNewAccount_CreatesVpnAccountAndFirstRenewalAtomically()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        job_context.InjectJobContext(6, "User6", "User6");

        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.RemoveAll(account => account.UserId == 6);

        wallet_moq.Data[6] =
        [
            new WalletEntity
            {
                Id = 903,
                UserId = 6,
                Amount = 2000,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        var before = vpn_account_moq.Data.Count;

        // the invoice NewAccount issued carries the quote (Docs/29): 25GB/1u
        // prices as 60 + 30 - 0 = 90 days on the website formula, and the
        // burst axis travels with its base (Docs/37)
        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 555,
            UserId = 6,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 90 روزه و 1 کاربره",
            TotalPrice = 170,
            Payable = 170,
            Action = "n|User6t|User6o|1r",
            PlanId = 1,
            QuoteUsers = 1,
            QuoteDays = 90,
            QuoteTraffic = 25 * StaticValues.BytesInGigLong,
            QuoteBandwidth = 4,
            QuoteBandwidthBurst = 8,
            ActorId = 6,
        });

        var result = await plan_app.SettlePurchase(6, null, "n|User6t|User6o|1r", 555);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        // D9: the VPN account and its first renewal exist together, pinned to
        // the chosen realm with the D3 username
        var account = vpn_account_moq.Data.Single(a => a.Username == "User6");
        Assert.Equal(6, account.UserId);
        Assert.Equal(1, account.RealmId);
        Assert.Equal(VpnAccountStatus.Active, account.Status);
        Assert.False(string.IsNullOrEmpty(account.VpnPassword));

        var renewal = renewal_moq.Data.Single(r => r.VpnAccountId == account.Id);
        Assert.Equal(25, renewal.TrafficLimit / StaticValues.BytesInGigLong);
        // monthly pricing derives the expiry from the traffic share (Docs/17):
        // 25GB/1u → 60 + 30 - 0 = 90 days
        Assert.Equal((short)90, renewal.TimeLimitInDays);
        // Docs/50 phase 7 (2026-12-26): no merged projection — an ordinary grant's window
        // derives from its start + days, and the head starts counting usage from now
        Assert.Null(renewal.ExpirationDate);
        Assert.Null(renewal.CumulativeTrafficLeft);
        Assert.NotNull(renewal.UsageAtStart);
        Assert.NotNull(renewal.AppliedAt);
        Assert.Equal(4, renewal.RateLimitInMeg);
        Assert.Equal(8, renewal.RateLimitBurstInMeg);

        // the wallet debit happened on the payer (the radius push itself is
        // covered by RenewalStackingTest/SettleRenewal below)
        Assert.Contains(wallet_moq.Data[6], w => w.Direction == BalanceDirection.Debit && w.InvoiceCode == 555);
    }

    [Fact]
    public async Task SettleRenewal_StaleAccount_MigratesRealm()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();

        // User3 is stale (last activity one day beyond the 7-day window)
        job_context.InjectJobContext(99, "User99", "User3");

        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 904,
                UserId = 99,
                Amount = 3000,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        LegacyInvoice(scope.ServiceProvider, 7008, 99, "User3t|2u|30d|25g|1r", price: 130);

        var result = await plan_app.SettlePurchase(99, null, "User3t|2u|30d|25g|1r", 7008);

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        // D6: username and stacked state travel to the user-chosen realm —
        // the real dispatcher pins the new realm before the repo save
        var account = vpn_account_moq.Data.Single(a => a.Username == "User3");
        Assert.Equal(1, account.RealmId);
    }

    [Fact]
    public async Task SuggestUsername_Scenarios()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        // user with no VPN account yet: the bare base — the account prefix,
        // defaulted to the panel username (Docs/42 D3)
        job_context.InjectJobContext(6, "User6", "User6");

        account_moq.Data["User6"].Owner = null;
        account_moq.Data["User6"].Type = PanelUserType.AccountCreator;

        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.RemoveAll(account => account.UserId == 6);

        (await plan_app.SuggestUsername()).Data.Should().Be("User6");

        // user whose bare base is taken by their own VPN account: first
        // free incremental suffix
        job_context.InjectJobContext(2, "User2", "User2");
        account_moq.Data["User2"].Type = PanelUserType.AccountCreator;
        (await plan_app.SuggestUsername()).Data.Should().Be("User22");

        // Docs/42: the base is the account prefix, not the panel username —
        // a changed prefix moves the suggestion into its own namespace
        account_moq.Data["User2"].AccountPrefix = "alias2";
        (await plan_app.SuggestUsername()).Data.Should().Be("alias2");

        // a cleared prefix is the admin's deliberate freeze: friendly refusal
        account_moq.Data["User2"].AccountPrefix = null;
        (await Assert.ThrowsAsync<UserException>(() => plan_app.SuggestUsername()))
            .UserMessage.Should().Contain("پیشوند اکانت");
    }

    /// <summary>
    /// Docs/42 + Docs/44: the on-behalf suggestion. The base follows the target
    /// owner's prefix (not the acting admin's), the ladder gate stays on the
    /// actor, the owner-prefix gate follows the target, and the admin keeps the
    /// on-behalf tool while the global freeze is on.
    /// </summary>
    [Fact]
    public async Task SuggestUsername_TargetMatrix()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var options = provider.GetRequiredService<IOptions<ManagementOptions>>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User2"].Type = PanelUserType.Customer;
        account_moq.Data["User6"].AccountPrefix = "shop6";

        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.RemoveAll(account => account.UserId == 6);

        // the on-behalf suggestion bases on the target owner's prefix, not the
        // acting admin's — exactly the username NewAccount would issue
        job_context.InjectJobContext(99, "User99", "User99");

        (await plan_app.SuggestUsername(target: "User6")).Data.Should().Be("shop6");

        // a prefix-less target is the owner's freeze — the same friendly
        // refusal the purchase gives
        account_moq.Data["User6"].AccountPrefix = null;

        (await Assert.ThrowsAsync<UserException>(() => plan_app.SuggestUsername(target: "User6")))
            .UserMessage.Should().Be("برای ساخت اکانت جدید، ادمین باید برای این کاربر پیشوند اکانت تعیین کند!");

        // the ladder gate stays on the actor: a Customer is refused even with a
        // well-prefixed target
        account_moq.Data["User6"].AccountPrefix = "shop6";
        job_context.InjectJobContext(2, "User2", "User2");

        (await Assert.ThrowsAsync<UserException>(() => plan_app.SuggestUsername(target: "User6")))
            .UserMessage.Should().Be("ساخت اکانت جدید برای این حساب فعال نیست!");

        // the freeze: a manager is refused, the admin keeps the on-behalf tool
        options.Value.AllowNewAccount = false;
        job_context.InjectJobContext(5, "User5", "User5");

        (await Assert.ThrowsAsync<UserException>(() => plan_app.SuggestUsername(target: "User8")))
            .UserMessage.Should().Be("ساخت اکانت جدید در حال حاضر غیرفعال است!");

        job_context.InjectJobContext(99, "User99", "User99");

        (await plan_app.SuggestUsername(target: "User6")).Data.Should().Be("shop6");

        options.Value.AllowNewAccount = true;
    }

    /// <summary>
    /// Docs/42: the global AllowNewAccount freeze. While off (the production
    /// posture) every non-admin issuance is refused — self and on behalf —
    /// while the admin's on-behalf tool, renewals, top-ups and the account
    /// estimate stay open; the account-less estimate mirrors the purchase.
    /// </summary>
    [Fact]
    public async Task NewAccount_GlobalFreezeMatrix()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var billing_app = provider.GetRequiredService<IBillingApplication>();
        var options = provider.GetRequiredService<IOptions<ManagementOptions>>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        account_moq.Data["User6"].Owner = null;
        account_moq.Data["User6"].Type = PanelUserType.AccountCreator;
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        wallet_moq.Data[6] = [];
        wallet_moq.Data[2] = [];

        options.Value.AllowNewAccount = false;

        // an AccountCreator buying for itself → refused
        job_context.InjectJobContext(6, "User6", "User6");

        (await Assert.ThrowsAsync<UserException>(() => plan_app.NewAccount(null, 1, 1, 30, 25)))
            .UserMessage.Should().Be("ساخت اکانت جدید در حال حاضر غیرفعال است!");

        // the account-less estimate mirrors the purchase refusal (Docs/34:
        // an estimate prices exactly what the purchase would refuse)
        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.Estimate(account_id: null, realm_id: 1, users: 1, days: 30, gigabytes: 25)))
            .UserMessage.Should().Be("ساخت اکانت جدید در حال حاضر غیرفعال است!");

        // the suggestion endpoint refuses as well (resilient preview)
        (await Assert.ThrowsAsync<UserException>(() => plan_app.SuggestUsername()))
            .UserMessage.Should().Be("ساخت اکانت جدید در حال حاضر غیرفعال است!");

        // a manager buying for its own dependent → refused too
        job_context.InjectJobContext(5, "User5", "User5");

        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.NewAccount(null, 1, 1, 30, 25, target: "User8")))
            .UserMessage.Should().Be("ساخت اکانت جدید در حال حاضر غیرفعال است!");

        // a renewal quote and a top-up stay the way out of debt while frozen
        job_context.InjectJobContext(2, "User2", "User2");
        Assert.NotNull(await plan_app.Estimate(account_id: 2, users: 2, days: 120, gigabytes: 25));
        Assert.NotNull((await billing_app.IssueTopUp(800)).Data);

        // the admin stays the on-behalf tool while the freeze is on
        job_context.InjectJobContext(99, "User99", "User99");

        var on_behalf = await plan_app.NewAccount(null, 1, 1, 30, 25, target: "User2");

        Assert.Equal(2, on_behalf.Code / 100);

        // with the key back on, a non-admin issues again — unchanged behaviour
        options.Value.AllowNewAccount = true;
        job_context.InjectJobContext(6, "User6", "User6");

        Assert.Equal(2, (await plan_app.NewAccount(null, 1, 1, 30, 25)).Code / 100);
    }

    /// <summary>
    /// Docs/42: the owner-prefix gate. No prefix → the friendly refusal for
    /// NewAccount and the account-less Estimate, for a self purchase and an
    /// admin's on-behalf one alike (the gate follows the target owner); a
    /// set prefix — even one different from the panel username — bases the
    /// usernames of the purchases that follow.
    /// </summary>
    [Fact]
    public async Task NewAccount_OwnerPrefixGateMatrix()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var invoice_moq = provider.GetRequiredService<InvoiceRepositoryMoq>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        account_moq.Data["User6"].Owner = null;
        account_moq.Data["User6"].Type = PanelUserType.AccountCreator;
        account_moq.Data["User6"].AccountPrefix = null;
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        wallet_moq.Data[6] = [];

        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.RemoveAll(account => account.UserId == 6);

        // no prefix: the self purchase and its estimate are refused
        job_context.InjectJobContext(6, "User6", "User6");

        (await Assert.ThrowsAsync<UserException>(() => plan_app.NewAccount(null, 1, 1, 30, 25)))
            .UserMessage.Should().Be("برای ساخت اکانت جدید، ادمین باید برای این کاربر پیشوند اکانت تعیین کند!");

        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.Estimate(account_id: null, realm_id: 1, users: 1, days: 30, gigabytes: 25)))
            .UserMessage.Should().Be("برای ساخت اکانت جدید، ادمین باید برای این کاربر پیشوند اکانت تعیین کند!");

        // the gate follows the target owner, not the actor: an admin (its own
        // prefix set) is still refused on behalf of the prefix-less target
        job_context.InjectJobContext(99, "User99", "User99");

        (await Assert.ThrowsAsync<UserException>(() =>
                plan_app.NewAccount(null, 1, 1, 30, 25, target: "User6")))
            .UserMessage.Should().Be("برای ساخت اکانت جدید، ادمین باید برای این کاربر پیشوند اکانت تعیین کند!");

        // a changed prefix (no longer the panel username) carries the
        // namespace: usernames base on it, the action keeps the owner
        account_moq.Data["User6"].AccountPrefix = "shop6";
        job_context.InjectJobContext(6, "User6", "User6");

        var result = await plan_app.NewAccount(username: "shop6-main", realm_id: 1, users: 1, days: 30, gigabytes: 25);

        Assert.Equal(2, result.Code / 100);

        var invoice = invoice_moq.Data.Single(i => i.Code == result.Data!.InvoiceCode);
        Assert.Equal("n|shop6-maint|User6o|1r", invoice.Action);

        // the bare suggestion of the same namespace lands with the next call
        var bare = await plan_app.NewAccount(username: null, realm_id: 1, users: 1, days: 30, gigabytes: 25);

        Assert.Equal("n|shop6t|User6o|1r",
            invoice_moq.Data.Single(i => i.Code == bare.Data!.InvoiceCode).Action);
    }

    /// <summary>
    /// Docs/42 D6: the settlement takes the username the invoice carries —
    /// its base is never re-checked. A prefix cleared or changed between
    /// issue and settlement still delivers; only the username's own shape
    /// and global uniqueness stay guarded.
    /// </summary>
    [Fact]
    public async Task SettleNewAccount_DeliversDespiteTheOwnersPrefixChangedMidFlight()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();

        job_context.InjectJobContext(6, "User6", "User6");

        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.RemoveAll(account => account.UserId == 6);

        wallet_moq.Data[6] =
        [
            new WalletEntity
            {
                Id = 905,
                UserId = 6,
                Amount = 2000,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        // issued while the default prefix was in place; then the admin
        // cleared it before the money arrived
        account_moq.Data["User6"].AccountPrefix = null;

        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 556,
            UserId = 6,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 90 روزه و 1 کاربره",
            TotalPrice = 170,
            Payable = 170,
            Action = "n|User6t|User6o|1r",
            PlanId = 1,
            QuoteUsers = 1,
            QuoteDays = 90,
            QuoteTraffic = 25 * StaticValues.BytesInGigLong,
            ActorId = 6,
        });

        var cleared = await plan_app.SettlePurchase(6, null, "n|User6t|User6o|1r", 556);

        Assert.Equal(2, cleared.Code / 100);
        Assert.NotNull(vpn_account_moq.Data.Single(a => a.Username == "User6"));

        // a changed prefix is equally irrelevant to a paid delivery
        account_moq.Data["User6"].AccountPrefix = "moved6";

        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 557,
            UserId = 6,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 90 روزه و 1 کاربره",
            TotalPrice = 170,
            Payable = 170,
            Action = "n|User62t|User6o|1r",
            PlanId = 1,
            QuoteUsers = 1,
            QuoteDays = 90,
            QuoteTraffic = 25 * StaticValues.BytesInGigLong,
            ActorId = 6,
        });

        var moved = await plan_app.SettlePurchase(6, null, "n|User62t|User6o|1r", 557);

        Assert.Equal(2, moved.Code / 100);
        Assert.NotNull(vpn_account_moq.Data.Single(a => a.Username == "User62"));

        // the shape itself is still guarded — a broken invoice username
        // (nothing NewAccount could ever issue) is refused
        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 558,
            UserId = 6,
            Kind = InvoiceKind.Plan,
            Title = "broken",
            TotalPrice = 170,
            Payable = 170,
            Action = "n|User 6t|User6o|1r",
            PlanId = 1,
            QuoteUsers = 1,
            QuoteDays = 90,
            QuoteTraffic = 25 * StaticValues.BytesInGigLong,
            ActorId = 6,
        });

        (await Assert.ThrowsAsync<UserException>(() => plan_app.SettlePurchase(6, null, "n|User 6t|User6o|1r", 558)))
            .UserMessage.Should().Contain("نام کاربری VPN");
    }

    [Fact]
    public async Task Purchase_BelowThreshold_IsRefused_EstimateAndTopUpStayOpen()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var billing_app = provider.GetRequiredService<IBillingApplication>();

        // User3 sits at −800 and User6 at −1600: below the floor (T = 0 while
        // the rule is off) no purchase invoice is issued (Docs/15 D11)
        job_context.InjectJobContext(3, "User3", "User3");
        (await Assert.ThrowsAsync<UserException>(() => plan_app.Renewal(3, 2, 120, 25, null)))
            .UserMessage.Should().Be("ابتدا بدهی را تسویه کنید!");

        job_context.InjectJobContext(6, "User6", "User6");

        // Docs/40 D5: a first purchase needs an AccountCreator
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        account_moq.Data["User6"].Owner = null;
        account_moq.Data["User6"].Type = PanelUserType.AccountCreator;

        (await Assert.ThrowsAsync<UserException>(() => plan_app.NewAccount(null, 1, 1, 30, 25)))
            .UserMessage.Should().Be("ابتدا بدهی را تسویه کنید!");

        // the estimate and the top-up are the way out of the debt
        job_context.InjectJobContext(3, "User3", "User3");
        Assert.NotNull(await plan_app.Estimate(account_id: 3, users: 2, days: 120, gigabytes: 25));
        Assert.NotNull((await billing_app.IssueTopUp(800)).Data);
    }

    [Fact]
    public async Task Purchase_ThresholdFollowsTheConfiguredValue()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();

        job_context.InjectJobContext(3, "User3", "User3");

        try
        {
            // −800 is above a −5000 group floor: the purchase is issued
            UseGroupThreshold(provider, "User3", -5_000);

            var result = await plan_app.Renewal(3, 2, 120, 25, 1);

            Assert.Equal(2, result.Code / 100);
            Assert.Equal(-800, result.Data!.CurrentPrice);

            // −800 is below a −500 group floor
            UseGroupThreshold(provider, "User3", -500);

            (await Assert.ThrowsAsync<UserException>(() => plan_app.Renewal(3, 2, 120, 25, 1)))
                .UserMessage.Should().Be("ابتدا بدهی را تسویه کنید!");
        }
        finally
        {
            UseGroupThreshold(provider, "User3", null);
        }
    }

    private static void UseGroupThreshold(IServiceProvider provider, string username, int? threshold)
    {
        var groups = provider.GetRequiredService<UserGroupRepositoryMoq>();

        if (threshold is { } value)
        {
            groups.Data[0].Threshold = value;
            provider.GetRequiredService<PanelUserRepositoryMoq>().Data[username].GroupId = groups.Data[0].Id;
        }
        else
        {
            // cleanup: the user leaves the group — the groupless are unruled
            provider.GetRequiredService<PanelUserRepositoryMoq>().Data[username].GroupId = null;
        }
    }

    [Fact]
    public async Task Renewal_BlockedAccount_IsRefusedWithTheDebtMessage()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var plan_app = provider.GetRequiredService<IPlanApplication>();
        var vpn_account_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();

        // User2 pays (balance 1500) for an account the cascade blocked
        job_context.InjectJobContext(2, "User2", "User2");
        vpn_account_moq.Data.Single(account => account.Username == "User2").Status = VpnAccountStatus.Blocked;

        (await Assert.ThrowsAsync<UserException>(() => plan_app.Renewal(2, 2, 120, 25, null)))
            .UserMessage.Should().Be("ابتدا بدهی را تسویه کنید!");

        Assert.Equal(VpnAccountStatus.Blocked, vpn_account_moq.Data.Single(account => account.Username == "User2").Status);
    }
}
