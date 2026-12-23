using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Tools;
using WalletEntity = PhotonBypass.Domain.Account.Entity.WalletEntity;

namespace PhotonBypass.Test.Facts.LocalDatabase;

[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class AccountRepositoryTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage1 = "DbTest1";
    private const string TestPackage2 = "DbTest2";

    [Fact]
    public async Task Insert_Update_FetchSimple()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();

        // VpnAccount.RealmId is NOT NULL with an FK to Realm (Docs/22 D5)
        var realm = new RealmEntity { Name = "SimpleRealm" };
        await realm_repo.Save(realm);

        var user = new PanelUserEntity
        {
            Name = "Ali",
            Surname = "Mor",
            Password = PasswordHasher.Hash("password"),
            Username = "U0059",
            Email = "account@mail.com",
            Mobile = "+989120001234",
        };

        await user_repo.Save(user);

        var vpn_account = new VpnAccountEntity
        {
            UserId = user.Id,
            RealmId = realm.Id,
            Username = user.Username,
            VpnPassword = "my-password",
        };

        await vpn_repo.Save(vpn_account);

        var fetch_list = new List<PanelUserEntity?>
        {
            await user_repo.GetActiveUser(user.Id),
            await user_repo.GetUser(user.Username),
            await user_repo.GetUserByEmail(user.Email),
            await user_repo.GetUserByMobile(user.Mobile),
        };

        foreach (var saved in fetch_list)
        {
            Assert.NotNull(saved);
            Assert.True(saved.Id > 0);
            Assert.Equal(user.Id, saved.Id);
            Assert.Equal(user.Name, saved.Name);
            Assert.Equal(user.Surname, saved.Surname);
            Assert.Equal(user.Email, saved.Email);
            Assert.Equal(user.Password, saved.Password);
        }

        var vpn_fetch_list = new List<VpnAccountEntity?>
        {
            await vpn_repo.GetVisibleAccount(vpn_account.Id),
            await vpn_repo.GetAccount(vpn_account.Username),
        };

        foreach (var saved in vpn_fetch_list)
        {
            Assert.NotNull(saved);
            Assert.True(saved.Id > 0);
            Assert.Equal(vpn_account.Id, saved.Id);
            Assert.Equal(user.Id, saved.UserId);
            Assert.Equal(realm.Id, saved.RealmId);
            Assert.Equal(vpn_account.Username, saved.Username);
            Assert.Equal(vpn_account.VpnPassword, saved.VpnPassword);
        }

        user.Name = "Ali2";
        user.Surname = "Mor2";
        user.Password = PasswordHasher.Hash("password-x");
        user.Email = "account@mail.com";
        user.Mobile = "+989120001234";
        vpn_account.VpnPassword = "my-password-x";

        await user_repo.Save(user);
        await vpn_repo.Save(vpn_account);

        fetch_list =
        [
            await user_repo.GetActiveUser(user.Id),
            await user_repo.GetUser(user.Username),
            await user_repo.GetUserByEmail(user.Email),
            await user_repo.GetUserByMobile(user.Mobile),
        ];

        foreach (var saved in fetch_list)
        {
            Assert.NotNull(saved);
            Assert.True(saved.Id > 0);
            Assert.Equal(user.Id, saved.Id);
            Assert.Equal(user.Name, saved.Name);
            Assert.Equal(user.Surname, saved.Surname);
            Assert.Equal(user.Email, saved.Email);
            Assert.Equal(user.Password, saved.Password);
        }

        vpn_fetch_list =
        [
            await vpn_repo.GetVisibleAccount(vpn_account.Id),
            await vpn_repo.GetAccount(vpn_account.Username),
        ];

        foreach (var saved in vpn_fetch_list)
        {
            Assert.NotNull(saved);
            Assert.True(saved.Id > 0);
            Assert.Equal(vpn_account.Id, saved.Id);
            Assert.Equal(user.Id, saved.UserId);
            Assert.Equal(realm.Id, saved.RealmId);
            Assert.Equal(vpn_account.Username, saved.Username);
            Assert.Equal(vpn_account.VpnPassword, saved.VpnPassword);
        }
    }

    [Fact]
    public async Task LastCredentialRotateTime_RoundTripsThroughSaveAndFetch()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();

        var realm = new RealmEntity { Name = "RotateRealm" };
        await realm_repo.Save(realm);

        var user = new PanelUserEntity
        {
            Name = "Rotate",
            Surname = "Stamp",
            Password = PasswordHasher.Hash("password"),
            Username = "U0060",
            Email = "rotate-stamp@mail.com",
            Mobile = "+989120001235",
        };

        await user_repo.Save(user);

        // the rotation stamp starts null (column default) and survives a full
        // write/read cycle — this is the D4 throttle clock backing store
        var vpn_account = new VpnAccountEntity
        {
            UserId = user.Id,
            RealmId = realm.Id,
            Username = user.Username,
            VpnPassword = "uuid-before-rotation",
        };

        await vpn_repo.Save(vpn_account);

        var fetched = await vpn_repo.GetAccount(vpn_account.Username);
        Assert.NotNull(fetched);
        Assert.Null(fetched.LastCredentialRotateTime);

        var rotate_time = DateTime.Now.AddMinutes(-10);
        vpn_account.VpnPassword = "uuid-after-rotation";
        vpn_account.LastCredentialRotateTime = rotate_time;

        await vpn_repo.Save(vpn_account);

        fetched = await vpn_repo.GetAccount(vpn_account.Username);
        Assert.NotNull(fetched);
        Assert.Equal("uuid-after-rotation", fetched.VpnPassword);
        Assert.NotNull(fetched.LastCredentialRotateTime);
        // MSSQL datetime keeps ~3.3ms ticks: compare within a small window
        Assert.True((fetched.LastCredentialRotateTime.Value - rotate_time).Duration() < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task GetTargetArea()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

        var user = await user_repo.GetUser("User99");
        Assert.NotNull(user);

        var targets = (await user_repo.GetActiveTargetArea(user.Id))
            .Select(x => x.Username)
            .ToHashSet();

        Assert.Equal(4, targets.Count);
        Assert.Contains("User11", targets);
        Assert.Contains("User12", targets);
        Assert.Contains("User13", targets);
        Assert.Contains("User14", targets);
    }

    [Fact]
    public async Task GetAccountId()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

        var account_ids = await vpn_repo.GetAccountIdByUsername(["User99"]);
        Assert.NotNull(account_ids);
        Assert.Single(account_ids);
        Assert.Contains("User99", account_ids.Keys);
    }

    [Fact]
    public async Task SearchUsers_ScopeSearchPagingAndPlanJoin()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<ITrafficDataRepository>();

        var manager = new PanelUserEntity
        {
            Username = "SchMgr",
            Password = PasswordHasher.Hash("password"),
            Email = "sch-mgr@mail.com",
            Mobile = "+989120000081",
        };
        await user_repo.Save(manager);

        var sub_active = new PanelUserEntity
        {
            Username = "SchSubOne",
            Password = PasswordHasher.Hash("password"),
            Owner = manager.Id,
            Email = "sch-sub1@mail.com",
            Mobile = "+989120000082",
        };
        var sub_inactive = new PanelUserEntity
        {
            Username = "SchSubTwo",
            Password = PasswordHasher.Hash("password"),
            Owner = manager.Id,
            Email = "sch-sub2@mail.com",
            Mobile = "+989120000083",
        };
        await user_repo.Save([sub_active, sub_inactive]);
        await user_repo.SetDeactivated([sub_inactive.Id]);

        var seeded = await SeedPlanAsync(scope, sub_active, "Sch");

        // Docs/24 D6: the overview row carries the customer-facing title too
        seeded.Realm.Title = "سرور تست";
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();
        await realm_repo.Save(seeded.Realm);

        // one VPN account per subordinate; the inactive user's account mirrors
        // its deactivated state at account level (Docs/22 D12)
        var planned_account = seeded.Account;
        var unplanned_account = new VpnAccountEntity
        {
            UserId = sub_inactive.Id,
            RealmId = seeded.Realm.Id,
            Username = sub_inactive.Username,
            VpnPassword = "vpn",
        };
        await vpn_repo.Save(unplanned_account);
        await vpn_repo.SetStatus([unplanned_account.Id], VpnAccountStatus.Deactivated);

        await renewal_repo.Save(new RenewalEntity
        {
            VpnAccountId = planned_account.Id,
            SimultaneousUser = 3,
            TrafficLimit = 25,
            TimeLimitInDays = 120,
            // D16: the view reads the stacked expiry stored at purchase time
            ExpirationDate = DateTime.Now.AddDays(120),
            WalletDebit = seeded.Debit.Id,
        });

        await traffic_repo.Save(new TrafficDataEntity
        {
            VpnAccountId = planned_account.Id,
            NasId = seeded.Nas.Id,
            SessionId = "sch-session-1",
            StartSession = DateTime.Now.AddHours(-1),
            DataIn = 3,
            DataOut = 2,
        });

        // a second account of the active subordinate on an unlimited-connections
        // plan (Docs/29): NULL is a limit value here, not "no renewal"
        var unlimited_account = new VpnAccountEntity
        {
            UserId = sub_active.Id,
            RealmId = seeded.Realm.Id,
            Username = sub_active.Username + "2",
            VpnPassword = "vpn",
        };
        await vpn_repo.Save(unlimited_account);

        await renewal_repo.Save(new RenewalEntity
        {
            VpnAccountId = unlimited_account.Id,
            SimultaneousUser = null,
            TrafficLimit = null,
            TimeLimitInDays = 30,
            ExpirationDate = DateTime.Now.AddDays(30),
            WalletDebit = seeded.Debit.Id,
        });

        // manager scope: both subordinates, the inactive one included
        var (rows, total) = await user_repo.SearchUsers(manager.Id, null, 1, 20);

        Assert.Equal(2, total);
        Assert.All(rows, row => Assert.Equal("SchMgr", row.Owner));

        Assert.Single(rows, row => row.Username == "SchSubOne");
        var unplanned_row = Assert.Single(rows, row => row.Username == "SchSubTwo");
        Assert.Equal(PanelUserStatus.Deactivated, unplanned_row.Status);

        // IDEAS 5: the panel-user id rides on every row (the key of the
        // batched balance read) next to the profile fields of the user card
        Assert.All(rows, row => Assert.True(row.Id > 0));
        Assert.Equal(sub_active.Id, rows.Single(row => row.Username == "SchSubOne").Id);
        Assert.Equal(sub_active.Mobile, rows.Single(row => row.Username == "SchSubOne").Mobile);
        Assert.False(rows.Single(row => row.Username == "SchSubOne").IsEmailValid);

        // the plan summary nests under each VPN account (Docs/22 §3.6)
        var overview = await vpn_repo.GetAccountsOverview(["SchSubOne", "SchSubTwo"]);

        var planned = Assert.Single(overview, row => row.AccountId == planned_account.Id);
        Assert.Equal((byte)3, planned.SimultaneousUser);
        Assert.Equal(20, planned.TrafficLeft); // 25G limit - 5G used
        Assert.NotNull(planned.ExpirationDate);

        // IDEAS 5: the card prints the plan from these fields — HasPlan follows
        // PlanState.RenewalId, the only signal a nullable limit cannot fake
        Assert.True(planned.HasPlan);
        Assert.Equal(25, planned.TrafficLimit);
        Assert.Equal((short?)120, planned.TimeLimitInDays);
        Assert.Equal(5, planned.TrafficUsed);
        Assert.Null(planned.RateLimitInMeg);

        // Docs/31 D1: the switcher renders the overview rows — the title and
        // the system identifier both ride on the wire
        Assert.Equal("SchRealm", planned.RealmName);
        Assert.Equal("سرور تست", planned.RealmTitle);

        // unlimited connections is still a plan
        var unlimited = Assert.Single(overview, row => row.AccountId == unlimited_account.Id);
        Assert.True(unlimited.HasPlan);
        Assert.Null(unlimited.SimultaneousUser);
        Assert.Null(unlimited.TrafficLimit);
        Assert.Null(unlimited.TrafficUsed);
        Assert.Equal((short?)30, unlimited.TimeLimitInDays);

        var unplanned = Assert.Single(overview, row => row.Owner == "SchSubTwo");
        Assert.Null(unplanned.SimultaneousUser);
        Assert.Equal(VpnAccountStatus.Deactivated, unplanned.Status);
        Assert.False(unplanned.HasPlan);
        Assert.Null(unplanned.TrafficLimit);
        Assert.Null(unplanned.TimeLimitInDays);
        Assert.Null(unplanned.TrafficUsed);
        Assert.Null(unplanned.ExpirationDate);

        // Docs/31 D1/D4: the all-status batch read lists Deactivated accounts
        // (the switcher and the access area); the visible set without them
        // stays for the sweep and threshold paths
        var by_users = await vpn_repo.GetByUsers([sub_active.Id, sub_inactive.Id]);
        Assert.Equal(3, by_users.Count);
        Assert.Contains(by_users, row => row.Id == unplanned_account.Id);

        var visible_by_users = await vpn_repo.GetVisibleByUsers([sub_active.Id, sub_inactive.Id]);
        Assert.Equal(2, visible_by_users.Count);
        Assert.DoesNotContain(visible_by_users, row => row.Id == unplanned_account.Id);

        // admin scope + search over username/name
        var (_, admin_total) = await user_repo.SearchUsers(null, "SchSub", 1, 20);
        Assert.Equal(2, admin_total);

        var (search_rows, search_total) = await user_repo.SearchUsers(null, "SchSubOne", 1, 20);
        Assert.Equal(1, search_total);
        Assert.Equal("SchSubOne", search_rows.Single().Username);

        // paging (SchMgr + SchSubOne + SchSubTwo)
        var (page1, paged_total) = await user_repo.SearchUsers(null, "Sch", 1, 2);
        Assert.Equal(3, paged_total);
        Assert.Equal(2, page1.Count);

        var (page2, _) = await user_repo.SearchUsers(null, "Sch", 2, 2);
        Assert.Single(page2);

        // the demote guard counts only active subordinates
        Assert.True(await user_repo.HasActiveSubordinate(manager.Id));

        await user_repo.SetDeactivated([sub_active.Id]);

        Assert.False(await user_repo.HasActiveSubordinate(manager.Id));
    }

    [Fact]
    public async Task PlanState_StackedRenewals_ReturnsOneRow_TheLatestRenewal()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var plan_state_repo = scope.ServiceProvider.GetRequiredService<IPlanStateRepository>();
        var stacked = await SeedStackedPlanAsync(scope, "Stack");

        var rows = await plan_state_repo.GetAll();

        // DATETIME keeps ~3.3ms ticks: compare within a small window
        var latest_expiration = stacked.Renewals[2].ExpirationDate!.Value;

        void AssertLatestRenewal(PlanStateEntity? state)
        {
            Assert.NotNull(state);
            Assert.Equal((byte)3, state.SimultaneousUser);
            Assert.Equal(30, state.TrafficLimit);
            Assert.Equal(latest_expiration, state.ExpirationDate!.Value, TimeSpan.FromSeconds(1));
        }

        AssertLatestRenewal(Assert.Single(rows, row => row.Id == stacked.Plan.Account.Id));
        AssertLatestRenewal(await plan_state_repo.GetPlanState(stacked.Plan.Account.Id));

        var unrenewed = Assert.Single(rows, row => row.Id == stacked.UnrenewedAccount.Id);
        Assert.Null(unrenewed.TrafficLimit);
        Assert.Null(unrenewed.TimeLimitInDays);
    }

    [Fact]
    public async Task GetAccountsOverview_StackedRenewal_NestsLatestRenewal_WithoutRowMultiplication()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var stacked = await SeedStackedPlanAsync(scope, "Overview");

        // a session is booked to the band it starts in (cumulative BEFORE the
        // row): 10 and 20 fill the first two plans, the last 5 start in the
        // third band [30, 60) — 35 of the stacked 60 in total
        var sessions = new[] { 10L, 20L, 5L }
            .Select((gigabytes, index) => new TrafficDataEntity
            {
                VpnAccountId = stacked.Plan.Account.Id,
                NasId = stacked.Plan.Nas.Id,
                SessionId = $"stacked-session-{index}",
                StartSession = DateTime.Now.AddHours(index - 3),
                DataIn = gigabytes,
                DataOut = 0,
            })
            .ToList();
        await scope.ServiceProvider.GetRequiredService<ITrafficDataRepository>().Save(sessions);

        var overview = await scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>()
            .GetAccountsOverview([stacked.Owner.Username]);

        var row = Assert.Single(overview, row => row.AccountId == stacked.Plan.Account.Id);
        Assert.Equal((byte)3, row.SimultaneousUser);
        Assert.Equal(25, row.TrafficLeft); // 60G stacked limit - 35G used
    }

    /// <summary>
    /// Docs/50 §5.3: while the account's usage sits in an EARLIER renewal's
    /// band (or there is no usage row at all), the latest renewal used to get
    /// a NULL TrafficLeft that every reader treated as unlimited. The view
    /// must derive the latest renewal's remaining traffic from the account's
    /// total usage against the stacked band end.
    /// </summary>
    [Fact]
    public async Task PlanState_LatestRenewal_TrafficLeftCountsUsageOutsideItsOwnBand()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var stacked = await SeedStackedPlanAsync(scope, "BandFix");
        var plan_state_repo = scope.ServiceProvider.GetRequiredService<IPlanStateRepository>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<ITrafficDataRepository>();

        // 12 GB booked inside the FIRST band [0, 10): the latest renewal's own
        // band [30, 60) is never reached — the merged policy still owes the
        // account 60 - 12 = 48, never an unlimited NULL
        await traffic_repo.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = stacked.Plan.Account.Id,
                NasId = stacked.Plan.Nas.Id,
                SessionId = "bandfix-early-usage",
                StartSession = DateTime.Now.AddHours(-3),
                DataIn = 12,
                DataOut = 0,
            },
        ]);

        var state = await plan_state_repo.GetPlanState(stacked.Plan.Account.Id);

        Assert.NotNull(state);
        Assert.Equal(48, state.TrafficLeft);
        Assert.Equal(30, state.TrafficLimit);

        // no usage row at all: the remaining traffic is the full stacked
        // limit, not an unlimited NULL
        var quiet_owner = new PanelUserEntity
        {
            Username = "BandFixQuiet",
            Password = PasswordHasher.Hash("password"),
        };
        await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().Save(quiet_owner);

        var quiet_plan = await SeedPlanAsync(scope, quiet_owner, "BandFixQ");
        await scope.ServiceProvider.GetRequiredService<IRenewalRepository>().Save(new RenewalEntity
        {
            VpnAccountId = quiet_plan.Account.Id,
            TrafficLimit = 50,
            TimeLimitInDays = 30,
            ExpirationDate = DateTime.Now.AddDays(30),
            WalletDebit = quiet_plan.Debit.Id,
        });

        var quiet_state = await plan_state_repo.GetPlanState(quiet_plan.Account.Id);

        Assert.NotNull(quiet_state);
        Assert.Equal(50, quiet_state.TrafficLeft);

        // an unlimited-traffic latest renewal keeps TrafficLeft NULL — an
        // unlimited axis never reads as a number, even with usage present
        var unlimited_owner = new PanelUserEntity
        {
            Username = "BandFixUnlimited",
            Password = PasswordHasher.Hash("password"),
        };
        await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().Save(unlimited_owner);

        var unlimited_plan = await SeedPlanAsync(scope, unlimited_owner, "BandFixU");
        await scope.ServiceProvider.GetRequiredService<IRenewalRepository>().Save(new RenewalEntity
        {
            VpnAccountId = unlimited_plan.Account.Id,
            TrafficLimit = null,
            TimeLimitInDays = 30,
            ExpirationDate = DateTime.Now.AddDays(30),
            WalletDebit = unlimited_plan.Debit.Id,
        });
        await traffic_repo.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = unlimited_plan.Account.Id,
                NasId = unlimited_plan.Nas.Id,
                SessionId = "bandfix-unlimited-usage",
                StartSession = DateTime.Now.AddHours(-1),
                DataIn = 7,
                DataOut = 0,
            },
        ]);

        var unlimited_state = await plan_state_repo.GetPlanState(unlimited_plan.Account.Id);

        Assert.NotNull(unlimited_state);
        Assert.Null(unlimited_state.TrafficLeft);
    }

    [Fact]
    public async Task PlanState_BurstRate_RoundTripsThroughTheViewAndTheOverview()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage2, this);

        var provider = scope.ServiceProvider;

        var owner = new PanelUserEntity
        {
            Username = "BurstOwner",
            Password = PasswordHasher.Hash("password"),
        };
        await provider.GetRequiredService<IPanelUserRepository>().Save(owner);

        var seeded = await SeedPlanAsync(scope, owner, "Burst");

        await provider.GetRequiredService<IRenewalRepository>().Save(new RenewalEntity
        {
            VpnAccountId = seeded.Account.Id,
            SimultaneousUser = 2,
            TimeLimitInDays = 30,
            ExpirationDate = DateTime.Now.AddDays(30),
            RateLimitInMeg = 4,
            RateLimitBurstInMeg = 8,
            WalletDebit = seeded.Debit.Id,
        });

        // TotalPlanState repeats the burst column at every nesting level;
        // PlanState and both overview reads must carry it (Docs/37)
        var state = await provider.GetRequiredService<IPlanStateRepository>().GetPlanState(seeded.Account.Id);

        Assert.NotNull(state);
        Assert.Equal(4, state.RateLimitInMeg);
        Assert.Equal(8, state.RateLimitBurstInMeg);

        var overview = await provider.GetRequiredService<IVpnAccountRepository>()
            .GetAccountsOverview([owner.Username]);

        var row = Assert.Single(overview, row => row.AccountId == seeded.Account.Id);
        Assert.Equal(4, row.RateLimitInMeg);
        Assert.Equal(8, row.RateLimitBurstInMeg);
    }

    private sealed record PlanSeed(RealmEntity Realm, ServerEntity Nas, WalletEntity Debit, VpnAccountEntity Account);

    private sealed record StackedPlan(PanelUserEntity Owner, PlanSeed Plan, VpnAccountEntity UnrenewedAccount,
        List<RenewalEntity> Renewals);

    private static async Task<PlanSeed> SeedPlanAsync(IServiceScope scope, PanelUserEntity owner, string name)
    {
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

        // Renewal.WalletDebit has an FK to Wallet — seed the debit row first
        var debit = new WalletEntity
        {
            UserId = owner.Id,
            Amount = 100,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "seed debit",
        };
        await wallet_repo.Save(debit);

        // TrafficData.NasId has an FK to Server and VpnAccount.RealmId an FK
        // to Realm — seed realm + NAS first
        var realm = new RealmEntity { Name = name + "Realm" };
        await realm_repo.Save(realm);

        var nas = new ServerEntity
        {
            RealmId = realm.Id,
            IpAddress = "10.10.10.10",
            Name = name + "Nas",
            DomainName = name.ToLower() + "nas",
            CapacityBytes = 1_073_741_824,
        };
        await server_repo.Save(nas);

        var account = new VpnAccountEntity
        {
            UserId = owner.Id,
            RealmId = realm.Id,
            Username = owner.Username,
            VpnPassword = "vpn",
        };
        await vpn_repo.Save(account);

        return new PlanSeed(realm, nas, debit, account);
    }

    private static async Task<StackedPlan> SeedStackedPlanAsync(IServiceScope scope, string name)
    {
        var owner = new PanelUserEntity
        {
            Username = name + "Owner",
            Password = PasswordHasher.Hash("password"),
        };
        await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().Save(owner);

        var seeded = await SeedPlanAsync(scope, owner, name);

        var unrenewed_account = new VpnAccountEntity
        {
            UserId = owner.Id,
            RealmId = seeded.Realm.Id,
            Username = owner.Username + "2",
            VpnPassword = "vpn",
        };
        await scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>().Save(unrenewed_account);

        // inserted oldest first, so the highest Id is the latest renewal
        var renewals = Enumerable.Range(1, 3)
            .Select(number => new RenewalEntity
            {
                VpnAccountId = seeded.Account.Id,
                SimultaneousUser = (byte)number,
                TrafficLimit = number * 10,
                TimeLimitInDays = 30,
                ExpirationDate = DateTime.Now.AddDays(number * 10),
                WalletDebit = seeded.Debit.Id,
            })
            .ToList();
        await scope.ServiceProvider.GetRequiredService<IRenewalRepository>().Save(renewals);

        return new StackedPlan(owner, seeded, unrenewed_account, renewals);
    }
}
