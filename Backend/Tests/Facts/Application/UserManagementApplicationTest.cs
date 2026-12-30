using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Account.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockServerBridge;
using MikrotikUserModel = PhotonBypass.Mikrotik.Radius.Model.UserModel;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// User-management decision matrix (Docs/20 phase 4, §3): manager scoping and
/// forcing, D9 invariants (no admin creation/promotion/self-operations), the
/// demote-guard for managers with active subordinates, and owner
/// attach/detach validation including cycles and access-cache invalidation.
/// </summary>
public class UserManagementApplicationTest : UnitLevelServiceInitializer
{
    [Fact]
    public async Task GetList_ScopesManagerToSubordinates_AdminSeesAll()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User6"].Status = PanelUserStatus.Deactivated; // deactivated subordinates stay visible

        job_context.InjectJobContext(5, "User5", "User5");

        var manager_list = (await application.GetList(null, 1)).Data!;

        Assert.All(manager_list.Items, row => Assert.Equal("User5", row.Owner));
        Assert.Contains(manager_list.Items, row => row.Username == "User6");
        Assert.DoesNotContain(manager_list.Items, row => row.Username == "User99");

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var admin_list = (await application.GetList(null, 1)).Data!;

        Assert.Equal(account_moq.Data.Count, admin_list.TotalCount);
        Assert.Contains(admin_list.Items, row => row.Username == "User99");

        // a plain user gets a friendly 403 (defense in depth behind the policy)
        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.GetList(null, 1)))
            .HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task GetList_Balance_IsCounted_AndOnlyForAdmin()
    {
        using var admin_scope = App.Services.CreateScope();
        var provider = admin_scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var application = provider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;

        // User6: the completed credit counts, the unreviewed one never does
        // (Docs/52 §0)
        wallet_moq.Data[6] =
        [
            new WalletEntity { Id = 8, UserId = 6, Amount = 800, Direction = BalanceDirection.Credit, Status = BalanceStatus.Completed, Description = "test" },
            new WalletEntity { Id = 10, UserId = 6, Amount = 1600, Direction = BalanceDirection.Credit, Status = BalanceStatus.Verifying, Description = "test" },
        ];

        job_context.InjectJobContext(99, "User99", "User99");

        var admin_row = (await application.GetList(null, 1)).Data!.Items.Single(row => row.Username == "User6");

        admin_row.Balance.Should().Be(WalletRepositoryMoq.CountedBalance(wallet_moq.Data[6]));
        admin_row.Balance.Should().Be(800);

        // a rejected purchase stays counted; the unreviewed credit still never does
        wallet_moq.Data[6].Add(new WalletEntity
        {
            Id = 11, UserId = 6, Amount = 100, Direction = BalanceDirection.Debit, Status = BalanceStatus.Rejected, Description = "test",
        });

        var after_rejection = (await application.GetList(null, 1)).Data!.Items.Single(row => row.Username == "User6");

        after_rejection.Balance.Should().Be(WalletRepositoryMoq.CountedBalance(wallet_moq.Data[6]));
        after_rejection.Balance.Should().Be(700);

        // a manager never gets a balance — the grouped read is not even issued
        using var manager_scope = App.Services.CreateScope();
        var manager_provider = manager_scope.ServiceProvider;
        var manager_wallet_moq = manager_provider.GetRequiredService<WalletRepositoryMoq>();

        manager_provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User5"].Type = PanelUserType.Manager;
        manager_provider.GetRequiredService<IJobContext>().InjectJobContext(5, "User5", "User5");

        var manager_list = (await manager_provider.GetRequiredService<IUserManagementApplication>().GetList(null, 1)).Data!;

        manager_list.Items.Should().OnlyContain(row => row.Balance == null);
        manager_wallet_moq.Verify(wallet => wallet.GetBalances(It.IsAny<IEnumerable<int>>()), Times.Never);
    }

    [Fact]
    public async Task Create_ManagerForcesOwnSubordinate()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User5"].GroupId = 1;
        job_context.InjectJobContext(5, "User5", "User5");

        PanelUserEntity? created = null;
        account_moq.OnSave += account => created = account;

        var result = await application.Create(new CreateUserModel
        {
            Username = "new_sub",
            Password = "Passw0rd1",
            Email = "new_sub@gmail.com",
            Mobile = "+989120000001",
        });

        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(created);
        Assert.Equal(5, created!.Owner);
        Assert.Equal(PanelUserType.Dependent, created.Type);
        Assert.Equal(1, created.GroupId);

        // a manager cannot pick a type or an owner (Docs/20 §3, Docs/40)
        await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "new_sub2", Password = "Passw0rd1", Email = "n2@gmail.com", Mobile = "+989120000002",
            Type = PanelUserType.Manager,
        }));

        await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "new_sub3", Password = "Passw0rd1", Email = "n3@gmail.com", Mobile = "+989120000003",
            Owner = "User4",
        }));
    }

    [Fact]
    public async Task Create_AdminGuards()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User5"].GroupId = 1;
        job_context.InjectJobContext(99, "User99", "User99");

        // D9: no admin creation, no promotion path
        await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "new_admin", Password = "Passw0rd1", Email = "na@gmail.com", Mobile = "+989120000010",
            Type = PanelUserType.Admin,
        }));

        // owner must be an active manager
        await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "new_owned", Password = "Passw0rd1", Email = "no@gmail.com", Mobile = "+989120000011",
            Owner = "User4",
        }));

        // an owned user must be a Dependent (Docs/40 D2)
        await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "new_owned2", Password = "Passw0rd1", Email = "no2@gmail.com", Mobile = "+989120000017",
            Type = PanelUserType.Customer,
            Owner = "User5",
        }));

        PanelUserEntity? created = null;
        account_moq.OnSave += account => created = account;

        var result = await application.Create(new CreateUserModel
        {
            Username = "new_manager",
            Password = "Passw0rd1",
            Email = "nm@gmail.com",
            Mobile = "+989120000012",
            Type = PanelUserType.Manager,
        });

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(PanelUserType.Manager, created!.Type);
        Assert.Null(created.Owner);
        Assert.Equal(1, created.GroupId);

        // the default ladder value of an admin creation is Customer
        PanelUserEntity? plain = null;
        account_moq.OnSave += account => plain = account;

        await application.Create(new CreateUserModel
        {
            Username = "plain_user", Password = "Passw0rd1", Email = "pl@gmail.com", Mobile = "+989120000018",
        });

        Assert.Equal(PanelUserType.Customer, plain!.Type);

        // initial password is mandatory (D12)
        await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "no_pass", Password = "", Email = "np@gmail.com", Mobile = "+989120000013",
        }));

        // no owner and no explicit group: the website group
        PanelUserEntity? website_user = null;
        account_moq.OnSave += account => website_user = account;
        var website = await application.Create(new CreateUserModel
        {
            Username = "web_user", Password = "Passw0rd1", Email = "wu@gmail.com", Mobile = "+989120000014",
        });
        Assert.Equal(2, website.Code / 100);
        Assert.Equal(1, website_user!.GroupId);

        // an explicit group applies only when there is no owner
        var groups = scope.ServiceProvider.GetRequiredService<UserGroupRepositoryMoq>();
        groups.Data.Add(new UserGroupEntity { Id = 2, Code = "partners", Title = "شرکا", Created = DateTime.UtcNow });
        PanelUserEntity? grouped = null;
        account_moq.OnSave += account => grouped = account;
        var explicit_group = await application.Create(new CreateUserModel
        {
            Username = "partner_user", Password = "Passw0rd1", Email = "pu@gmail.com", Mobile = "+989120000015",
            GroupId = 2,
        });
        Assert.Equal(2, explicit_group.Code / 100);
        Assert.Equal(2, grouped!.GroupId);

        // a manager with no group cannot create a user
        account_moq.Data["User5"].GroupId = null;
        job_context.InjectJobContext(5, "User5", "User5");
        var missing = await Assert.ThrowsAsync<UserException>(() => application.Create(new CreateUserModel
        {
            Username = "orphan", Password = "Passw0rd1", Email = "or@gmail.com", Mobile = "+989120000016",
        }));
        Assert.Contains("گروه", missing.UserMessage);
    }

    /// <summary>
    /// Docs/42: the admin-only set-prefix matrix — set/change/clear on any
    /// non-admin target, friendly 409 on a taken prefix, pattern validation
    /// before anything is written, self/admin-target/manager/plain-user
    /// refusals — and the History rows for each transition.
    /// </summary>
    [Fact]
    public async Task SetPrefix_AdminMatrixAndGuards()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        job_context.InjectJobContext(99, "User99", "User99");

        var history_target = account_moq.Data["User5"].Id;
        var history_before = history_moq.Data.Count(history => history.Target == history_target);

        // set, then change
        var set = await application.SetPrefix("User5", "sales5");
        Assert.Equal(2, set.Code / 100);
        Assert.Equal("sales5", account_moq.Data["User5"].AccountPrefix);

        await application.SetPrefix("User5", "shop5");
        Assert.Equal("shop5", account_moq.Data["User5"].AccountPrefix);

        // clear — null and blank behave the same, and the message says what
        // the freeze means for the target
        var cleared = await application.SetPrefix("User5", " ");
        Assert.Equal(2, cleared.Code / 100);
        Assert.Null(account_moq.Data["User5"].AccountPrefix);

        // History: one row per transition (set / change / clear)
        var prefix_rows = history_moq.Data.Where(history => history.Target == history_target).Skip(history_before).ToList();
        Assert.Equal(3, prefix_rows.Count);
        Assert.Contains(prefix_rows, row => row.Description!.Contains("«sales5»"));
        Assert.Contains(prefix_rows, row => row.Description!.Contains("«shop5»"));
        Assert.Contains(prefix_rows, row => row.Description!.Contains("مسدود"));

        // invalid values are refused before anything is written
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User2", "no")))
            .UserMessage.Should().Contain("پیشوند اکانت");
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User2", "9start")))
            .UserMessage.Should().Contain("پیشوند اکانت");

        // a prefix carried by another user → friendly 409
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User5", "User3")))
            .HttpCode.Should().Be(409);

        // the target's own prefix never blocks re-asserting it
        account_moq.Data["User5"].AccountPrefix = "shop5";
        var keep = await application.SetPrefix("User5", "shop5");
        Assert.Equal(2, keep.Code / 100);

        // self and the admin account are out of scope (D9 shape)
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User99", "me99")))
            .UserMessage.Should().Contain("خود");
        account_moq.Data["User4"].Type = PanelUserType.Admin;
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User4", "other4")))
            .UserMessage.Should().Contain("ادمین");

        // only the admin: a manager — even over its own subordinate — and a
        // plain user are refused
        job_context.InjectJobContext(5, "User5", "User5");
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User6", "sub6")))
            .HttpCode.Should().Be(403);

        job_context.InjectJobContext(2, "User2", "User2");
        (await Assert.ThrowsAsync<UserException>(() => application.SetPrefix("User3", "p3")))
            .HttpCode.Should().Be(403);
    }

    /// <summary>
    /// Docs/51 §4: the personal threshold override — set, change, clear with
    /// the group-floor fallback, the ≤ 0 rule, and the admin-only matrix.
    /// </summary>
    [Fact]
    public async Task SetPersonalThreshold_AdminMatrixAndGuards()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var history_target = account_moq.Data["User2"].Id;
        var history_before = history_moq.Data.Count(history => history.Target == history_target);

        // set, then change
        var set = await application.SetPersonalThreshold("User2", -100_000);
        Assert.Equal(2, set.Code / 100);
        Assert.Equal(-100_000, account_moq.Data["User2"].PersonalThreshold);

        await application.SetPersonalThreshold("User2", -50_000);
        Assert.Equal(-50_000, account_moq.Data["User2"].PersonalThreshold);

        // clear: the group floor applies again
        var cleared = await application.SetPersonalThreshold("User2", null);
        Assert.Equal(2, cleared.Code / 100);
        Assert.Null(account_moq.Data["User2"].PersonalThreshold);

        // History: one row per transition (set / change / clear)
        var threshold_rows = history_moq.Data.Where(history => history.Target == history_target).Skip(history_before).ToList();
        Assert.Equal(3, threshold_rows.Count);
        Assert.Contains(threshold_rows, row => row.Description!.Contains("-100,000"));
        Assert.Contains(threshold_rows, row => row.Description!.Contains("-50,000"));
        Assert.Contains(threshold_rows, row => row.Description!.Contains("آستانه گروه"));

        // the ≤ 0 rule: a personal threshold is a debt allowance, never positive
        (await Assert.ThrowsAsync<UserException>(() => application.SetPersonalThreshold("User2", 1)))
            .UserMessage.Should().Contain("آستانه شخصی");

        // the admin account is out of scope
        (await Assert.ThrowsAsync<UserException>(() => application.SetPersonalThreshold("User99", -1)))
            .UserMessage.Should().Contain("ادمین");

        // only the admin: a manager and a plain user are refused
        job_context.InjectJobContext(5, "User5", "User5");
        (await Assert.ThrowsAsync<UserException>(() => application.SetPersonalThreshold("User6", -1)))
            .HttpCode.Should().Be(403);
    }

    /// <summary>
    /// Docs/42: the user list carries the prefix, and the derived
    /// canCreateAccount follows the ladder <c>and</c> the namespace root —
    /// a cleared prefix closes the capability without touching the type.
    /// </summary>
    [Fact]
    public async Task GetList_CarriesThePrefix_TheDerivedCapabilityNeedsIt()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var row = (await application.GetList(null, 1)).Data!.Items.Single(row => row.Username == "User10");

        // the fixture default: prefix = panel username
        Assert.Equal("User10", row.AccountPrefix);

        account_moq.Data["User10"].Type = PanelUserType.AccountCreator;

        var capable = (await application.GetList(null, 1)).Data!.Items.Single(row => row.Username == "User10");
        Assert.True(capable.CanCreateAccount);

        account_moq.Data["User10"].AccountPrefix = null;

        var frozen = (await application.GetList(null, 1)).Data!.Items.Single(row => row.Username == "User10");
        Assert.Null(frozen.AccountPrefix);
        Assert.False(frozen.CanCreateAccount);
        // the type itself is untouched — the freeze is orthogonal to the ladder
        Assert.Equal(PanelUserType.AccountCreator, frozen.Type);
    }

    [Fact]
    public async Task SetType_DemoteGuardAndD9()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager; // owns active User6/User8/User9
        job_context.InjectJobContext(99, "User99", "User99");

        // promoting to Admin is refused (D9)
        await Assert.ThrowsAsync<UserException>(
            () => application.SetType("User5", PanelUserType.Admin));

        // the admin cannot change its own type (D9)
        await Assert.ThrowsAsync<UserException>(
            () => application.SetType("User99", PanelUserType.Customer));

        // demoting a manager with active subordinates is refused (§3 guard)
        await Assert.ThrowsAsync<UserException>(
            () => application.SetType("User5", PanelUserType.Customer));

        account_moq.Data["User6"].Status = PanelUserStatus.Deactivated;
        account_moq.Data["User8"].Status = PanelUserStatus.Deactivated;
        account_moq.Data["User9"].Status = PanelUserStatus.Deactivated;

        var result = await application.SetType("User5", PanelUserType.Customer);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(PanelUserType.Customer, account_moq.Data["User5"].Type);
    }

    [Fact]
    public async Task SetOwner_AttachDetachAndCycleGuard()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User5"].GroupId = 1;
        account_moq.Data["User4"].GroupId = 1;
        job_context.InjectJobContext(99, "User99", "User99");

        // set-owner accepts a Dependent target only (Docs/40 D2)
        await Assert.ThrowsAsync<UserException>(() => application.SetOwner("User4", "User5"));

        await application.SetType("User4", PanelUserType.Dependent);

        // attach: the owner must be an active manager; the group stays put
        var attach = await application.SetOwner("User4", "User5");

        Assert.Equal(2, attach.Code / 100);
        Assert.Equal(account_moq.Data["User5"].Id, account_moq.Data["User4"].Owner);
        Assert.Equal(1, account_moq.Data["User4"].GroupId);

        // detach
        var detach = await application.SetOwner("User4", null);

        Assert.Equal(2, detach.Code / 100);
        Assert.Null(account_moq.Data["User4"].Owner);
        Assert.Equal(PanelUserType.Dependent, account_moq.Data["User4"].Type);

        // self-ownership and non-manager owners are refused
        await Assert.ThrowsAsync<UserException>(() => application.SetOwner("User5", "User5"));
        await Assert.ThrowsAsync<UserException>(() => application.SetOwner("User4", "User2"));

        // cycle: 5 owns 6, attaching 5 under 6 must be refused
        account_moq.Data["User6"].Type = PanelUserType.Manager;
        account_moq.Data["User6"].Owner = account_moq.Data["User5"].Id;
        account_moq.Data["User5"].Type = PanelUserType.Dependent;

        await Assert.ThrowsAsync<UserException>(() => application.SetOwner("User5", "User6"));
    }

    [Fact]
    public async Task Management_Operations_InvalidateTargetArea()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        cache.Set("TargetArea|User5", new TargetAreaModel(), TimeSpan.FromHours(1));

        await application.SetType("User5", PanelUserType.Manager);

        Assert.Null(cache.Get("TargetArea|User5"));
    }

    [Fact]
    public async Task Create_InvalidatesActorsTargetArea()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User5"].Type = PanelUserType.Manager;
        account_moq.Data["User5"].GroupId = 1;
        job_context.InjectJobContext(5, "User5", "User5");

        // the manager's login-time area, filled before the subordinate existed
        cache.Set("TargetArea|User5", new TargetAreaModel(), TimeSpan.FromHours(1));

        var result = await application.Create(new CreateUserModel
        {
            Username = "new_sub",
            Password = "Passw0rd1",
            Email = "new_sub@gmail.com",
            Mobile = "+989120000001",
        });

        Assert.Equal(2, result.Code / 100);

        // IDEAS 5 D9: the ?target= endpoints rebuild the area on the next call,
        // so the fresh subordinate is reachable in the same session
        Assert.Null(cache.Get("TargetArea|User5"));
    }

    [Fact]
    public async Task SetPasswordAndStatus_ManagerSubordinateGuards()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User5"].Type = PanelUserType.Manager; // owns 6/8/9, not User2
        job_context.InjectJobContext(5, "User5", "User5");

        (await Assert.ThrowsAsync<UserException>(() => application.SetPassword("User2", "NewPassword")))
            .HttpCode.Should().Be(403);

        var reset = await application.SetPassword("User6", "NewPassword1");

        Assert.Equal(2, reset.Code / 100);

        await Assert.ThrowsAsync<UserException>(() => application.SetPassword("User6", " "));

        (await Assert.ThrowsAsync<UserException>(() => application.SetStatus("User2", PanelUserStatus.Deactivated)))
            .HttpCode.Should().Be(403);

        var deactivate = await application.SetStatus("User6", PanelUserStatus.Deactivated);

        Assert.Equal(2, deactivate.Code / 100);
        Assert.Equal(PanelUserStatus.Deactivated, account_moq.Data["User6"].Status);

        // a manager cannot deactivate itself (not its own subordinate either way)
        (await Assert.ThrowsAsync<UserException>(() => application.SetStatus("User5", PanelUserStatus.Deactivated)))
            .HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task SetType_ManagerPromotionMatrix()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User5"].Type = PanelUserType.Manager;
        job_context.InjectJobContext(5, "User5", "User5");

        // the manager promotes its own dependent to Customer — the
        // promotion detaches it (Docs/40: «مستقل کردن»)
        var grant = await application.SetType("User6", PanelUserType.Customer);

        Assert.Equal(2, grant.Code / 100);
        Assert.Equal(PanelUserType.Customer, account_moq.Data["User6"].Type);
        Assert.Null(account_moq.Data["User6"].Owner);

        // AccountCreator is the other manager-promotable value (re-attached
        // first — the previous promotion detached the user)
        account_moq.Data["User6"].Owner = account_moq.Data["User5"].Id;
        await application.SetType("User6", PanelUserType.AccountCreator);

        Assert.Equal(PanelUserType.AccountCreator, account_moq.Data["User6"].Type);

        // Manager itself — or a demotion — is not the manager's to give
        await Assert.ThrowsAsync<UserException>(() => application.SetType("User6", PanelUserType.Manager));
        await Assert.ThrowsAsync<UserException>(() => application.SetType("User6", PanelUserType.Dependent));

        // outside the subordinate area → 403
        (await Assert.ThrowsAsync<UserException>(() => application.SetType("User2", PanelUserType.Customer)))
            .HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task SetAccountStatus_Suspension_PushesImmediateRadiusDeactivation()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var tik4_net_moq = scope.ServiceProvider.GetRequiredService<Tik4NetHandlerMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var user3_account_id = vpn_account_moq.Data.Single(account => account.Username == "User3").Id;

        var user_data_dictionary = tik4_net_moq.GetData<MikrotikUserModel>()
            .ToDictionary(user => user.Id ?? string.Empty, user => user.Name);

        var suspended = false;
        tik4_net_moq.OnExecute += (command_text, parameters) =>
        {
            if (command_text != "/user-manager/user/set") return;

            var id = parameters.Where(parameter => parameter.Name == ".id")
                .Select(parameter => parameter.Value)
                .FirstOrDefault();

            if (id != null && user_data_dictionary.GetValueOrDefault(id) == "User3" &&
                parameters.Any(parameter => parameter.Name == "disabled"))
            {
                suspended = true;
            }
        };

        var result = await application.SetAccountStatus(user3_account_id, VpnAccountStatus.Suspended);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(VpnAccountStatus.Suspended,
            vpn_account_moq.Data.Single(account => account.Username == "User3").Status);
        Assert.True(suspended, "the VPN suspension must reach the radius adapter immediately");
    }

    [Fact]
    public async Task SetAccountStatus_ImmediateSyncFailure_DoesNotFailTheOperation()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var user3_account_id = vpn_account_moq.Data.Single(account => account.Username == "User3").Id;

        // best-effort contract: the adapter outage is logged, the status still
        // lands and the hourly sweep reconciles the radius side later
        server_moq.Setup(x => x.GetAllActiveRadius())
            .ReturnsAsync(() => throw new Exception("radius down"));

        var result = await application.SetAccountStatus(user3_account_id, VpnAccountStatus.Suspended);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(VpnAccountStatus.Suspended,
            vpn_account_moq.Data.Single(account => account.Username == "User3").Status);
    }

    [Fact]
    public async Task SetAccountStatus_SameStatus_ShortCircuitsWithoutSideEffects()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var user3_account_id = vpn_account_moq.Data.Single(account => account.Username == "User3").Id;

        VpnAccountEntity? saved = null;
        PanelUserEntity? saved_panel_user = null;
        account_moq.OnSave += account => saved_panel_user = account;
        vpn_account_moq.OnSave += account => saved = account;

        var result = await application.SetAccountStatus(user3_account_id, VpnAccountStatus.Active);

        Assert.Equal(2, result.Code / 100);
        Assert.Null(saved);
        Assert.Null(saved_panel_user);
        Assert.Empty(history_moq.Data.Where(history => history.Target == account_moq.Data["User3"].Id));
    }

    [Fact]
    public async Task SetStatus_DeactivationCarriesActiveOnly_AndReactivationRestoresOnlyThose()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var vpn_account_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();
        var application = provider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        // User6 owns three accounts: one active, one manager-suspended, one debt-blocked
        vpn_account_moq.Data.Add(new VpnAccountEntity { Id = 60, UserId = 6, RealmId = 1, Username = "User60", VpnPassword = "x", Status = VpnAccountStatus.Suspended });
        vpn_account_moq.Data.Add(new VpnAccountEntity { Id = 61, UserId = 6, RealmId = 1, Username = "User61", VpnPassword = "x", Status = VpnAccountStatus.Blocked });

        var synced = new List<(int[] Ids, VpnAccountStatus From, VpnAccountStatus To)>();
        vpn_account_moq.OnSetStatusFrom += (ids, from, to) => synced.Add(([.. ids], from, to));

        (await application.SetStatus("User6", PanelUserStatus.Deactivated)).Code.Should().Be(200);

        Assert.Equal(VpnAccountStatus.Deactivated, vpn_account_moq.Data.Single(a => a.Id == 6).Status);
        Assert.Equal(VpnAccountStatus.Suspended, vpn_account_moq.Data.Single(a => a.Id == 60).Status);
        Assert.Equal(VpnAccountStatus.Blocked, vpn_account_moq.Data.Single(a => a.Id == 61).Status);

        // only the account that changed reaches the radius sync
        var deactivation = synced.Should().ContainSingle().Which;
        deactivation.Ids.Should().Equal(6);
        deactivation.From.Should().Be(VpnAccountStatus.Active);
        deactivation.To.Should().Be(VpnAccountStatus.Deactivated);

        (await application.SetStatus("User6", PanelUserStatus.Active)).Code.Should().Be(200);

        Assert.Equal(VpnAccountStatus.Active, vpn_account_moq.Data.Single(a => a.Id == 6).Status);
        Assert.Equal(VpnAccountStatus.Suspended, vpn_account_moq.Data.Single(a => a.Id == 60).Status);
        Assert.Equal(VpnAccountStatus.Blocked, vpn_account_moq.Data.Single(a => a.Id == 61).Status);

        var reactivation = synced.Skip(1).Should().ContainSingle().Which;
        reactivation.Ids.Should().Equal(6);
        reactivation.From.Should().Be(VpnAccountStatus.Deactivated);
        reactivation.To.Should().Be(VpnAccountStatus.Active);
    }

    [Fact]
    public async Task SetStatus_Reactivation_SkipsAnAccountWithARejectedPurchase()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var vpn_account_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var application = provider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        // the panel user was deactivated (account 6 → Deactivated) and its
        // purchase (renewal 4 ← debit 8) was revoked by a receipt rejection
        var user6_account = vpn_account_moq.Data.Single(a => a.Id == 6);
        user6_account.Status = VpnAccountStatus.Deactivated;
        account_moq.Data["User6"].Status = PanelUserStatus.Deactivated;
        wallet_moq.Data[6].Single(w => w.Id == 8).Status = BalanceStatus.Rejected;

        var synced_ids = new List<int>();
        vpn_account_moq.OnSetStatusFrom += (ids, _, _) => synced_ids.AddRange(ids);

        (await application.SetStatus("User6", PanelUserStatus.Active)).Code.Should().Be(200);

        // D4: a hand-driven path never opens a debt-blocked account
        Assert.Equal(VpnAccountStatus.Deactivated, user6_account.Status);
        Assert.Empty(synced_ids);

        // once the debt is settled the same reactivation goes through
        wallet_moq.Data[6].Single(w => w.Id == 8).Status = BalanceStatus.Completed;
        (await application.SetStatus("User6", PanelUserStatus.Deactivated)).Code.Should().Be(200);
        (await application.SetStatus("User6", PanelUserStatus.Active)).Code.Should().Be(200);

        Assert.Equal(VpnAccountStatus.Active, user6_account.Status);
        synced_ids.Should().Equal(6);
    }

    [Fact]
    public async Task SetAccountStatus_BlockedIsSystemOnly_AndActiveIsRefusedWhileDebtBlocked()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var job_context = provider.GetRequiredService<IJobContext>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var vpn_account_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var application = provider.GetRequiredService<IUserManagementApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var user6_account = vpn_account_moq.Data.Single(a => a.Id == 6);
        user6_account.Status = VpnAccountStatus.Blocked;

        // the purchase of account 6 (renewal 4 ← debit 8) is rejected
        wallet_moq.Data[6].Single(w => w.Id == 8).Status = BalanceStatus.Rejected;

        (await Assert.ThrowsAsync<UserException>(() => application.SetAccountStatus(6, VpnAccountStatus.Blocked)))
            .UserMessage.Should().Contain("تسویه بدهی");
        (await Assert.ThrowsAsync<UserException>(() => application.SetAccountStatus(6, VpnAccountStatus.Active)))
            .UserMessage.Should().Contain("مسدود");

        // suspending a blocked account is still a management call (D13)
        (await application.SetAccountStatus(6, VpnAccountStatus.Suspended)).Code.Should().Be(200);

        // with the purchase restored the manual activation is allowed again
        wallet_moq.Data[6].Single(w => w.Id == 8).Status = BalanceStatus.Completed;
        user6_account.Status = VpnAccountStatus.Suspended;

        (await application.SetAccountStatus(6, VpnAccountStatus.Active)).Code.Should().Be(200);
        Assert.Equal(VpnAccountStatus.Active, user6_account.Status);
    }
}
