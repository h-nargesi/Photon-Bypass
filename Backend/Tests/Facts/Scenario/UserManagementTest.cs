using FluentAssertions;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Result;
using PhotonBypass.Test.Initializer;
using System.Net.Http.Json;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// User list and management endpoints over real HTTP (Docs/20 phase 4,
/// Docs/40): type scoping of the list, the creation matrix (manager vs
/// admin), the D9 invariants (no admin creation/promotion/self-operations),
/// the set-type matrix (promotion detaches, demote-guard), owner
/// attach/detach rules (Dependent targets only) and cache-invalidation
/// effects. Each test seeds its own manager/subordinate pair (the scenario
/// database is shared by the whole class).
/// </summary>
public class UserManagementTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    private record Fixture(string Manager, string Subordinate, string Inactive);

    private async Task<Fixture> SeedManager(string tag)
    {
        var fixture = new Fixture($"um_mgr{tag}", $"um_sub{tag}", $"um_inactive{tag}");

        using var scope = ServiceProvider.CreateScope();
        var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

        await InsertAccount(fixture.Manager, PanelUserType.Manager);

        var manager_id = await panel_user_repo.GetActiveUserId(fixture.Manager);

        await InsertAccount(fixture.Subordinate, PanelUserType.Dependent, owner_id: manager_id);
        await InsertAccount(fixture.Inactive, PanelUserType.Dependent, owner_id: manager_id, status: PanelUserStatus.Deactivated);

        return fixture;
    }

    [Fact]
    public async Task List_ScopesByRole_SearchAndPaging()
    {
        var fixture = await SeedManager("40");

        // a plain user is refused by the Manager policy
        await Register("um_user43", "65", "Passw0rd1");
        await Login("um_user43", "Passw0rd1");
        await UserList(status: 403);

        // the manager sees exactly its own subordinates — inactive included
        await Login(fixture.Manager, "Passw0rd1");

        var manager_list = await UserList();

        Assert.Equal("2", manager_list["totalCount"]);
        Assert.All(ParseItems(manager_list), row => Assert.Equal(fixture.Manager, row["owner"]));
        Assert.Contains(ParseItems(manager_list), row => row["username"] == fixture.Inactive);
        Assert.DoesNotContain(ParseItems(manager_list), row => row["username"] == "um_user43");

        // IDEAS 5 D2: a manager never receives a wallet balance — the key is
        // absent from the payload, not merely null
        Assert.All(ParseItems(manager_list), row => Assert.False(row.ContainsKey("balance")));

        // search narrows by username fragment
        var search = await UserList(fixture.Inactive);

        Assert.Equal("1", search["totalCount"]);
        Assert.Equal(fixture.Inactive, ParseItems(search).Single()["username"]);

        // beyond the last page is empty but consistent
        var tail = await UserList(page: 2);

        Assert.Equal("2", tail["totalCount"]);
        Assert.Empty(ParseItems(tail));

        await UserList(page: 0, status: 4);

        // the admin sees everyone, itself included
        await Login("admin", "admin");

        var admin_list = await UserList("admin");

        Assert.Contains(ParseItems(admin_list), row => row["username"] == "admin");

        // …and the balance column: a +5 credit on the subordinate lands on its
        // row through the counted-balance read
        await WalletAdjust(fixture.Subordinate, 1, 5, "test");

        var funded = ParseItems(await UserList(fixture.Subordinate))
            .Single(row => row["username"] == fixture.Subordinate);

        Assert.True(funded.ContainsKey("balance"));
        Assert.Equal("5", funded["balance"]);

        var admin_scoped = await UserList(fixture.Inactive);

        var row = Assert.Single(ParseItems(admin_scoped));
        Assert.Equal(fixture.Manager, row["owner"]);
    }

    [Fact]
    public async Task Create_MatrixAndGuards()
    {
        var fixture = await SeedManager("44");
        await Login(fixture.Manager, "Passw0rd1");

        // manager: forced own dependent — no type or owner choice (Docs/40)
        await UserCreate("um_dep45", "InitPass1");

        // manager cannot pick type/owner (§3)
        await UserCreate("um_mgrtry47", "InitPass3", type: (int)PanelUserType.Manager, status: 4);
        await UserCreate("um_owntry48", "InitPass4", owner: fixture.Manager, status: 4);

        await Login("admin", "admin");

        // admin: manager account, and an owned dependent attached to it
        await UserCreate("um_submgr49", "InitPass5", type: (int)PanelUserType.Manager);
        await UserCreate("um_ind46", "InitPass2", type: (int)PanelUserType.Customer);
        await UserCreate("um_owned50", "InitPass6", owner: "um_submgr49");

        // an owned user must be a Dependent (Docs/40 D2)
        await UserCreate("um_ownind53", "InitPass9", type: (int)PanelUserType.Customer, owner: "um_submgr49", status: 4);

        // admin cannot create an admin (D9)
        await UserCreate("um_admin51", "InitPass7", type: (int)PanelUserType.Admin, status: 4);

        // duplicate username hits the unique-index path (409)
        await UserCreate("um_dep45", "InitPass8", status: 409);

        // the initial password is mandatory
        await UserCreate("um_nopass52", "", status: 4);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            var manager = await panel_user_repo.GetUser(fixture.Manager);
            var dependent = await panel_user_repo.GetUser("um_dep45");
            var independent = await panel_user_repo.GetUser("um_ind46");
            var sub_manager = await panel_user_repo.GetUser("um_submgr49");
            var owned = await panel_user_repo.GetUser("um_owned50");

            Assert.Equal(manager!.Id, dependent!.Owner);
            Assert.Equal(PanelUserType.Dependent, dependent.Type);
            Assert.Equal(PanelUserType.Customer, independent!.Type);
            Assert.Equal(PanelUserType.Manager, sub_manager!.Type);
            Assert.Equal(sub_manager.Id, owned!.Owner);
            Assert.Equal(PanelUserType.Dependent, owned!.Type);
        }

        // the created dependent can log in with the initial password (D12)
        await Login("um_dep45", "InitPass1");
    }

    [Fact]
    public async Task Create_ThenEditSubordinateProfile_InSameSession()
    {
        var fixture = await SeedManager("63");
        await Login(fixture.Manager, "Passw0rd1");

        // the manager creates a subordinate…
        await UserCreate("um_card64", "InitPass1");

        // …and reaches it through the ?target= endpoints right away: IDEAS 5
        // D9 drops the actor's cached target area on Create (403 before — the
        // area was filled at login, before the subordinate existed)
        await FullInfo("um_card64");
        await EditUser("um_card64", new Dictionary<string, string?>
        {
            ["email"] = "um_card64@gmail.com",
            ["mobile"] = "+989120000064",
        });

        using var scope = ServiceProvider.CreateScope();
        var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();

        var edited = await panel_user_repo.GetUser("um_card64");

        Assert.Equal("first-name", edited!.Name);

        // IDEAS 5 D8: the management edit is audited on the target
        var history = await history_repo.GetHistory(edited.Id, null, null);

        Assert.Contains(history, row => row.Title == "مدیریت" && row.Description == "اطلاعات پروفایل کاربر ویرایش شد.");
    }

    [Fact]
    public async Task SetPassword_Guards()
    {
        var fixture = await SeedManager("53");
        await Login(fixture.Manager, "Passw0rd1");

        await UserSetPassword(fixture.Subordinate, "RenewedPass1");

        await Login(fixture.Subordinate, "RenewedPass1");

        // manager cannot reset outside its area
        await Login(fixture.Manager, "Passw0rd1");
        await Register("um_outside54", "66", "Passw0rd1");
        await UserSetPassword("um_outside54", "WhateverPass1", status: 403);

        // admin can reset anyone but itself
        await Login("admin", "admin");
        await UserSetPassword("admin", "NoSelfReset", status: 403);
        await UserSetPassword("um_outside54", "AdminReset1");

        await Login("um_outside54", "AdminReset1");
    }

    [Fact]
    public async Task SetType_PromotionDemotionGuards()
    {
        var fixture = await SeedManager("55");

        await Register("um_user56", "67", "Passw0rd1");

        // set-type needs a manager (policy): a plain user is refused up front
        await Login("um_user56", "Passw0rd1");
        await UserSetType(fixture.Subordinate, PanelUserType.Customer, status: 403);

        // the manager reaches the endpoint but only its own dependents
        // qualify — and only for Customer/AccountCreator
        await Login(fixture.Manager, "Passw0rd1");
        await UserSetType("um_user56", PanelUserType.Customer, status: 403);
        await UserSetType(fixture.Subordinate, PanelUserType.Manager, status: 4);

        await Login("admin", "admin");

        // self-change and the Admin value are refused (D9)
        await UserSetType("admin", PanelUserType.Customer, status: 403);
        await UserSetType(fixture.Manager, PanelUserType.Admin, status: 4);

        // promote to manager…
        await UserSetType("um_user56", PanelUserType.Manager);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            Assert.Equal(PanelUserType.Manager, (await panel_user_repo.GetUser("um_user56"))!.Type);
        }

        // …demoting the seeded manager while it still has an active subordinate → refused
        await UserSetType(fixture.Manager, PanelUserType.Customer, status: 4);

        // after deactivating the subordinate the demotion succeeds (§3 guard)
        await UserSetStatus(fixture.Subordinate, PanelUserStatus.Deactivated);
        await UserSetType(fixture.Manager, PanelUserType.Customer);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            Assert.Equal(PanelUserType.Customer, (await panel_user_repo.GetUser(fixture.Manager))!.Type);
        }
    }

    [Fact]
    public async Task SetOwner_AttachDetachAndGuards()
    {
        var fixture = await SeedManager("57");
        await Register("um_user58", "68", "Passw0rd1");
        await Login("admin", "admin");

        // only a Dependent carries an owner (Docs/40 D2): the fresh
        // AccountCreator of the registration is refused
        await UserSetOwner("um_user58", fixture.Manager, status: 4);

        await UserSetType("um_user58", PanelUserType.Dependent);

        // the owner must be an active manager; self-ownership and admin
        // targets are refused
        await UserSetOwner("um_user58", "um_user58", status: 4);
        await UserSetOwner("um_user58", "admin", status: 4);
        await UserSetOwner("admin", fixture.Manager, status: 4);

        await UserSetOwner("um_user58", fixture.Manager);

        // attached in the same admin session — the manager can manage it
        // immediately (relationship checked live, not via the login cache)
        await Login(fixture.Manager, "Passw0rd1");
        await UserSetPassword("um_user58", "Attached1");
        await Login("um_user58", "Attached1");

        // detach: the manager loses the subordinate right away
        await Login("admin", "admin");
        await UserSetOwner("um_user58", null);

        await Login(fixture.Manager, "Passw0rd1");
        await UserSetPassword("um_user58", "Detached1", status: 403);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            // an ownerless dependent stays legal (Docs/40 D2)
            var detached = (await panel_user_repo.GetUser("um_user58"))!;

            Assert.Null(detached.Owner);
            Assert.Equal(PanelUserType.Dependent, detached.Type);
        }
    }

    [Fact]
    public async Task SetType_PromotionOpensOwnWallet()
    {
        var fixture = await SeedManager("59");

        // the dependent subordinate is gated out of its own wallet (D6)
        await Login(fixture.Subordinate, "Passw0rd1");
        await WalletHistory(status: 403);

        // the manager promotes its own subordinate to Customer — the
        // promotion detaches it («مستقل کردن», Docs/40)
        await Login(fixture.Manager, "Passw0rd1");
        await UserSetType(fixture.Subordinate, PanelUserType.Customer);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            var promoted = (await panel_user_repo.GetUser(fixture.Subordinate))!;

            Assert.Equal(PanelUserType.Customer, promoted.Type);
            Assert.Null(promoted.Owner);
        }

        // …and the gate opens for the account itself
        await Login(fixture.Subordinate, "Passw0rd1");
        var history = await WalletHistory();
        Assert.Equal("0", history["totalCount"]);

        // demoting to Dependent closes it again (admin-only path)
        await Login("admin", "admin");
        await UserSetType(fixture.Subordinate, PanelUserType.Dependent);

        await Login(fixture.Subordinate, "Passw0rd1");
        await WalletHistory(status: 403);

        // outside the manager's area → 403
        await Register("um_user60", "69", "Passw0rd1");
        await Login(fixture.Manager, "Passw0rd1");
        await UserSetType("um_user60", PanelUserType.Customer, status: 403);
    }

    /// <summary>
    /// Docs/42: set-prefix over real HTTP — the endpoint is admin-only (the
    /// manager is refused by the policy), the set/change/clear matrix lands
    /// in the database, invalid patterns and taken prefixes are friendly
    /// refusals, and a cleared prefix freezes the register→buy journey at
    /// new-account issuance.
    /// </summary>
    [Fact]
    public async Task SetPrefix_MatrixAndTheNewAccountGate()
    {
        var fixture = await SeedManager("70");

        // the manager is refused by the endpoint policy up front
        await Login(fixture.Manager, "Passw0rd1");
        await UserSetPrefix(fixture.Subordinate, "sub70", status: 403);

        await Login("admin", "admin");

        // set, change, clear — each state lands in the scenario database
        await UserSetPrefix(fixture.Subordinate, "sub70");
        await UserSetPrefix(fixture.Subordinate, "shop70");
        await UserSetPrefix(fixture.Subordinate, null);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            Assert.Null((await panel_user_repo.GetUser(fixture.Subordinate))!.AccountPrefix);
        }

        // guards: invalid pattern, a taken prefix (the seeded admin's), self
        await UserSetPrefix(fixture.Subordinate, "x", status: 4);
        await UserSetPrefix(fixture.Subordinate, "admin", status: 409);
        await UserSetPrefix("admin", "self70", status: 403);

        // the cleared prefix is the per-user freeze: a fresh website user
        // buys its first account while prefixed, and the issuance is refused
        // the moment the admin clears the prefix — with the friendly message
        // on the wire
        await Register("um_buyer71", "70", "Passw0rd1");
        await Login("um_buyer71", "Passw0rd1");

        var invoice = await NewAccount(null, 1, 1, 30, 25);

        Assert.NotNull(invoice["invoiceCode"]);

        await Login("admin", "admin");
        await UserSetPrefix("um_buyer71", null);

        await Login("um_buyer71", "Passw0rd1");

        var refused = await Client.PostAsJsonAsync("/api/plan/new-account", new NewAccountRequest
        {
            RealmId = 1,
            SimultaneousUserCount = 1,
            Days = 30,
            Gigabytes = 25,
        });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, refused.StatusCode);
        (await refused.Content.ReadFromJsonAsync<ApiResult>())!.Message.Should().Contain("پیشوند اکانت");

        // the freeze is new-account-only (Docs/42): a renewal of an existing
        // account never passes the prefix gate
        int buyer_account_id;

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var vpn_account_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

            var buyer_id = await panel_user_repo.GetActiveUserId("um_buyer71");

            await vpn_account_repo.Save(new VpnAccountEntity
            {
                UserId = buyer_id!.Value,
                RealmId = 1,
                Username = "um_buyer71",
                VpnPassword = "VpnPassword",
            });

            buyer_account_id = (await vpn_account_repo.GetAccount("um_buyer71"))!.Id;
        }

        var renewal = await Renewal(buyer_account_id, 1, 30, 25);

        Assert.NotNull(renewal["invoiceCode"]);
    }

    [Fact]
    public async Task SetStatus_Guards()
    {
        var fixture = await SeedManager("61");

        int account_id;

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var vpn_account_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

            // D9: a seeded panel user owns no VPN account — give the
            // subordinate one so the VPN-level status axis is exercisable
            var subordinate_id = await panel_user_repo.GetActiveUserId(fixture.Subordinate);

            await vpn_account_repo.Save(new VpnAccountEntity
            {
                UserId = subordinate_id!.Value,
                RealmId = 1,
                Username = fixture.Subordinate,
                VpnPassword = "VpnPassword",
            });

            account_id = (await vpn_account_repo.GetAccount(fixture.Subordinate))!.Id;
        }

        await Login(fixture.Manager, "Passw0rd1");

        // suspending only the VPN keeps the portal login working (D13)…
        await UserSetAccountStatus(account_id, VpnAccountStatus.Suspended);
        await Login(fixture.Subordinate, "Passw0rd1");

        // …while panel deactivation blocks it
        await Login(fixture.Manager, "Passw0rd1");
        await UserSetStatus(fixture.Subordinate, PanelUserStatus.Deactivated);
        await Login(fixture.Subordinate, "Passw0rd1", status: 4);

        // …and the account stays visible in the manager's list
        var list = await UserList();
        Assert.Contains(ParseItems(list), row => row["username"] == fixture.Subordinate && row["status"] == "2");

        // outside the area → 403; admin self → 403 (D9/D13)
        await Register("um_user62", "59", "Passw0rd1");
        await UserSetStatus("um_user62", PanelUserStatus.Deactivated, http_status: 403);

        await Login("admin", "admin");
        await UserSetStatus("admin", PanelUserStatus.Deactivated, http_status: 403);

        // the admin reactivates it and the login works again
        await UserSetStatus(fixture.Subordinate, PanelUserStatus.Active);
        await Login(fixture.Subordinate, "Passw0rd1");
    }
}
