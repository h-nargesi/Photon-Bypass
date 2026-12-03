using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// Payer separation in the money path (Docs/20 phase 2, D4/D6; Docs/29): the
/// invoice, wallet credit/debit and balance always belong to the paying user —
/// the acting user, or the target when an admin buys on their behalf — the
/// renewed plan belongs to the target, and a dependent account
/// (!AllowSelfService) is refused its own financial endpoints with a
/// user-friendly 403.
/// </summary>
public class PayerSeparationTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    [Fact]
    public async Task DependentUser_AllSelfFinancialEndpoints_Forbidden()
    {
        var username = "dep_self01";

        int account_id;

        await InsertAccount(username, UserTypes.None);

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
        await RegisterReceipt(999_999, text: "receipt", status: 403);
        await SettleWallet(999_999, status: 403);
    }

    [Fact]
    public async Task AdminRenewalOnBehalf_InvoiceAndDebitOnTarget_PlanOnTarget()
    {
        var target = "dep_target02";

        int account_id;

        // Docs/29: an admin's renewal of a target account is paid from the
        // target's wallet, so the target must own one
        await InsertAccount(target, UserTypes.AllowSelfService);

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
    public async Task AdminRenewalOnBehalf_TargetWithoutWallet_IsRefused()
    {
        var target = "dep_target04";

        int account_id;

        await InsertAccount(target, UserTypes.None);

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

        // no self-service wallet: the admin cannot pay for this target
        await Renewal(account_id, 1, 120, 50, status: 400);
    }

    [Fact]
    public async Task NewAccount_WithForeignTarget_IsRefused()
    {
        var target = "dep_target05";

        await InsertAccount(target, UserTypes.None);

        await Register("dep_payer06", "83", "Passw0rd1");
        await Login("dep_payer06", "Passw0rd1");

        // the on-behalf owner of a first purchase goes through the user-level
        // access check (Docs/29): a plain user owns no target but themself
        await NewAccount(username: null, realm_id: 1, users: 1, days: 120, gigs: 50, target: target, status: 403);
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
