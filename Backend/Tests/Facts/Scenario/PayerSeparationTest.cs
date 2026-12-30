using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// Payer separation in the money path (Docs/20 phase 2, D4/D6; Docs/29;
/// Docs/40 D3/D5): the invoice, wallet credit/debit and balance always belong
/// to the paying user — the acting user, or the payer the Docs/40 matrix
/// picks when an admin buys on their behalf (the dependent's manager, or the
/// target itself) — the renewed plan belongs to the target, and a dependent
/// account is refused its own financial endpoints with a user-friendly 403.
/// </summary>
public class PayerSeparationTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    [Fact]
    public async Task DependentUser_AllSelfFinancialEndpoints_Forbidden()
    {
        var username = "dep_self01";

        int account_id;

        await InsertAccount(username, PanelUserType.Dependent);

        // the dependent owns a VPN account (Docs/22 D9): the refusals below
        // come from the D6 self-service guard, not from a missing account
        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var vpn_account_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

            var user_id = await panel_user_repo.GetActiveUserId(username);

            await vpn_account_repo.Save(new VpnAccountEntity
            {
                UserId = user_id!.Value,
                RealmId = 1,
                Username = username,
                VpnPassword = "VpnPassword",
            });

            account_id = (await vpn_account_repo.GetAccount(username))!.Id;
        }

        await Login(username, "Passw0rd1");

        await Renewal(account_id, 1, 120, 50, status: 403);
        await Estimate(account_id, 1, 120, 50, status: 403);
        await Pay(50_000, status: 403);
        await GetInvoice(999_999, status: 403);
        await RegisterReceipt(999_999, 0, text: "receipt", status: 403);
        await SettleWallet(999_999, status: 403);
    }

    [Fact]
    public async Task AdminRenewalOnBehalf_AnOwnerlessTarget_PaysFromTarget_PlanOnTarget()
    {
        var target = "dep_target02";

        int account_id;

        // Docs/40 D3: an admin's renewal of an ownerless target (dependent
        // without a manager or an independent user) is paid from the target's
        // own wallet
        await InsertAccount(target, PanelUserType.Customer);

        // Docs/22 D9: the first purchase is always actor-scoped, so the
        // target's account is seeded directly (realm 1 = the scenario realm)
        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var vpn_account_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

            var target_id = await panel_user_repo.GetActiveUserId(target);

            await vpn_account_repo.Save(new VpnAccountEntity
            {
                UserId = target_id!.Value,
                RealmId = 1,
                Username = target,
                VpnPassword = "VpnPassword",
            });

            account_id = (await vpn_account_repo.GetAccount(target))!.Id;
        }

        await Login("admin", "admin");

        // on-behalf estimate is allowed (D6 gates only the self view)
        var estimate = await Estimate(account_id, 1, 120, 50);
        var price = int.Parse(estimate["price"]!);

        await FakeAddMoney(target, price);

        // the purchase target is the account itself: the payer derives from
        // the account's owner (Docs/29) — no user-level target on the request
        var renewal = await Renewal(account_id, 1, 120, 50);
        var code = int.Parse(renewal["invoiceCode"]!);

        // the response names the wallet that pays
        Assert.Equal(target, renewal["payer"]);

        // the invoice is the target's: the admin opens it in the target's
        // view, where no wallet is shown (D6/D10)
        var invoice = await GetInvoice(code, target: target);
        Assert.Equal("False", invoice["allowWallet"]);
        Assert.Equal(price.ToString(), invoice["totalPrice"]);

        await SettleWallet(code, target: target);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

            var admin_id = await panel_user_repo.GetActiveUserId("admin");
            var target_id = await panel_user_repo.GetActiveUserId(target);

            // the admin's wallet is not touched; the target paid, with the admin as the actor
            Assert.Equal(0, await wallet_repo.GetBalance(admin_id!.Value));
            Assert.Equal(0, await wallet_repo.GetBalance(target_id!.Value));
            Assert.Contains(await wallet_repo.GetTransactions(target_id.Value),
                w => w.Direction == BalanceDirection.Debit && w.InvoiceCode == code && w.ActorId == admin_id);
        }

        // the renewed plan is applied to the target's VPN account
        var plan_info = await PlanInfo(account_id);
        Assert.Equal(estimate["days"], plan_info["days"]);
        Assert.Equal(estimate["gigabytes"], plan_info["gigabytes"]);
        Assert.Equal(estimate["simultaneousUserCount"], plan_info["simultaneousUserCount"]);
    }

    [Fact]
    public async Task AdminRenewalOnBehalf_ADependentWithManager_PaysFromTheManagerWallet()
    {
        var manager = "dep_mgr04";
        var target = "dep_target04";

        int account_id;

        await InsertAccount(manager, PanelUserType.Manager);

        int manager_id;

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            manager_id = (await panel_user_repo.GetActiveUserId(manager))!.Value;
        }

        // the target is the manager's dependent: every on-behalf purchase of
        // its account pays from the manager's wallet (Docs/40 D3)
        await InsertAccount(target, PanelUserType.Dependent, owner_id: manager_id);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var vpn_account_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

            var target_id = await panel_user_repo.GetActiveUserId(target);

            await vpn_account_repo.Save(new VpnAccountEntity
            {
                UserId = target_id!.Value,
                RealmId = 1,
                Username = target,
                VpnPassword = "VpnPassword",
            });

            account_id = (await vpn_account_repo.GetAccount(target))!.Id;
        }

        await Login("admin", "admin");

        var estimate = await Estimate(account_id, 1, 120, 50);
        var price = int.Parse(estimate["price"]!);

        await FakeAddMoney(manager, price);

        var renewal = await Renewal(account_id, 1, 120, 50);
        var code = int.Parse(renewal["invoiceCode"]!);

        // the response names the wallet that pays: the manager, not the target
        Assert.Equal(manager, renewal["payer"]);

        // the admin settles the invoice from the manager's wallet view
        await SettleWallet(code, target: manager);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

            var admin_id = await panel_user_repo.GetActiveUserId("admin");
            var target_id = await panel_user_repo.GetActiveUserId(target);

            // the admin's and the target's wallets are untouched; the manager
            // paid, with the admin as the actor
            Assert.Equal(0, await wallet_repo.GetBalance(admin_id!.Value));
            Assert.Equal(0, await wallet_repo.GetBalance(target_id!.Value));
            Assert.Equal(0, await wallet_repo.GetBalance(manager_id));
            Assert.Contains(await wallet_repo.GetTransactions(manager_id),
                w => w.Direction == BalanceDirection.Debit && w.InvoiceCode == code && w.ActorId == admin_id);
        }

        // the renewed plan is applied to the target's VPN account
        var plan_info = await PlanInfo(account_id);
        Assert.Equal(estimate["days"], plan_info["days"]);
        Assert.Equal(estimate["gigabytes"], plan_info["gigabytes"]);
        Assert.Equal(estimate["simultaneousUserCount"], plan_info["simultaneousUserCount"]);
    }

    [Fact]
    public async Task NewAccount_WithForeignTarget_IsRefused()
    {
        var target = "dep_target05";

        await InsertAccount(target, PanelUserType.Customer);

        await Register("dep_payer06", "83", "Passw0rd1");
        await Login("dep_payer06", "Passw0rd1");

        // the on-behalf owner of a first purchase goes through the user-level
        // access check (Docs/29): a plain user owns no target but themself
        await NewAccount(username: null, realm_id: 1, users: 1, days: 120, gigs: 50, target: target, status: 403);
    }

    [Fact]
    public async Task NewAccount_ACustomerIsRefusedEvenForItself()
    {
        var customer = "dep_customer07";

        // Docs/40 D5: a Customer renews but never buys a first account — the
        // actor gate refuses it for its own account (an admin promotes it to
        // AccountCreator first)
        await InsertAccount(customer, PanelUserType.Customer);
        await Login(customer, "Passw0rd1");

        await NewAccount(username: null, realm_id: 1, users: 1, days: 120, gigs: 50, status: 403);

        // the estimate of a first purchase mirrors the same gate (Docs/34:
        // estimate = purchase)
        await EstimateFirstPurchase(1, 1, 120, 50, status: 403);
    }

    [Fact]
    public async Task NewAccount_AnAccountCreatorBuysForItself_AnAdminBuysForADependent()
    {
        // registration lands on AccountCreator (Docs/40 D6): the website
        // purchase funnel keeps working
        await Register("dep_creator08", "84", "Passw0rd1");
        await Login("dep_creator08", "Passw0rd1");

        await NewAccount(username: null, realm_id: 1, users: 1, days: 120, gigs: 50);

        // Docs/44 (Archive/todo-done.md — «دسترسی ساختن اکانت جدید باید روی actor بررسی شود»): the admin's on-behalf first purchase — an
        // ownerless dependent pays from its own wallet (Docs/40 D3) and the
        // settled VPN account belongs to the target
        var target = "dep_target09";

        await InsertAccount(target, PanelUserType.Dependent);

        await Login("admin", "admin");

        var purchase = await NewAccount(username: null, realm_id: 1, users: 1, days: 120, gigs: 50, target: target);
        var code = int.Parse(purchase["invoiceCode"]!);

        // the response names the wallet that pays — the target, not the admin
        Assert.Equal(target, purchase["payer"]);

        // the invoice is the target's: the admin opens it in the target's
        // view, where no wallet is shown (D6/D10)
        var invoice = await GetInvoice(code, target: target);
        var price = int.Parse(invoice["totalPrice"]!);

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();

            var target_id = await panel_user_repo.GetActiveUserId(target);

            // the invoice is issued on the payer (the target), the action
            // routes the new account to its owner
            var issued = await invoice_repo.GetByCode(code);
            Assert.Equal(target_id, issued.UserId);
            Assert.Equal($"n|{target}t|{target}o|1r", issued.Action);
        }

        await FakeAddMoney(target, price);
        await SettleWallet(code, target: target);

        using (var scope = ServiceProvider.CreateScope())
        {
            var vpn_account_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

            // the paid delivery: the VPN account belongs to the target
            // (Docs/42 D6: the username bases on the target's prefix)
            var account = await vpn_account_repo.GetAccount(target);
            Assert.NotNull(account);
            Assert.Equal(target, account.Username);
        }
    }

    [Fact]
    public async Task Pay_IssuesTopUpInvoiceForActor()
    {
        await Register("dep_payer03", "82", "Passw0rd1");
        await Login("dep_payer03", "Passw0rd1");

        var code = await Pay(50_000);

        Assert.NotNull(code);

        var invoice = await GetInvoice(code!.Value);
        Assert.Equal(((int)InvoiceKind.TopUp).ToString(), invoice["kind"]);
        Assert.Equal("50000", invoice["totalPrice"]);
        Assert.Equal("50000", invoice["payable"]);
    }
}
