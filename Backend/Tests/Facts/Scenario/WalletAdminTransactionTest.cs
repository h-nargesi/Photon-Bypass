using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// Admin wallet transaction and wallet history over real HTTP (Docs/20 phase
/// 3, D5): the admin-only adjust endpoint records an append-only Completed
/// row with the acting admin, negative balances are allowed, and history is
/// visible only to the owner (independent) or the admin — never a manager.
/// </summary>
public class WalletAdminTransactionTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    [Fact]
    public async Task Adjust_ByAdmin_RecordsCompletedRowWithActor()
    {
        var target = "wal_target01";

        await InsertAccount(target, PanelUserType.Customer);
        await Login("admin", "admin");

        await WalletAdjust(target, (short)BalanceDirection.Credit, 5_000, "پرداخت حضوری");

        using var scope = ServiceProvider.CreateScope();
        var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        var admin_id = (await panel_user_repo.GetActiveUserId("admin"))!.Value;
        var target_id = (await panel_user_repo.GetActiveUserId(target))!.Value;

        var row = Assert.Single(await wallet_repo.GetTransactions(target_id), w => w.ActorId != null);
        Assert.Equal(BalanceStatus.Completed, row.Status);
        Assert.Equal(BalanceDirection.Credit, row.Direction);
        Assert.Equal(5_000, row.Amount);
        Assert.Equal(admin_id, row.ActorId);
        Assert.Equal(5_000, await wallet_repo.GetBalance(target_id));

        // a debit beyond the balance is allowed — the wallet may go negative (D5)
        await WalletAdjust(target, (short)BalanceDirection.Debit, 6_000, "تصحیح حساب");

        Assert.Equal(-1_000, await wallet_repo.GetBalance(target_id));
    }

    [Fact]
    public async Task Adjust_ValidationAndPolicy()
    {
        await Login("admin", "admin");

        await WalletAdjust(null, (short)BalanceDirection.Credit, 0, "d", status: 4);
        await WalletAdjust(null, (short)BalanceDirection.Credit, -5, "d", status: 4);
        await WalletAdjust(null, (short)BalanceDirection.Credit, 100, " ", status: 4);
        await WalletAdjust(null, 0, 100, "d", status: 4);
        await WalletAdjust(null, (short)BalanceDirection.Credit, 100, new string('d', 200), status: 4);
        await WalletAdjust("wal_ghost02", (short)BalanceDirection.Credit, 100, "d", status: 4);

        // adjust is admin-only (Docs/20 §3): a plain user is refused by policy
        await Register("wal_user03", "62", "Passw0rd1");
        await Login("wal_user03", "Passw0rd1");

        await WalletAdjust(null, (short)BalanceDirection.Credit, 100, "d", status: 403);
        await WalletAdjust("wal_user03", (short)BalanceDirection.Credit, 100, "d", status: 403);
    }

    [Fact]
    public async Task WalletHistory_AccessMatrixAndContent()
    {
        var target = "wal_target04";

        // an ownerless dependent (Docs/40 D2): the D6 self-view refusal below
        // must come from the type, not from a missing manager
        await InsertAccount(target, PanelUserType.Dependent);
        await Login("admin", "admin");

        await WalletAdjust(target, (short)BalanceDirection.Credit, 2_000, "کیف پول اولیه");

        // admin on-behalf view carries the manual row with the actor username
        var admin_view = await WalletHistory(target);

        Assert.Equal("1", admin_view["totalCount"]);
        Assert.Equal("1", admin_view["totalPages"]);

        var item = Assert.Single(ParseItems(admin_view));
        Assert.Equal("2000", item["amount"]);
        Assert.Equal(((short)BalanceDirection.Credit).ToString(), item["direction"]);
        Assert.Equal("admin", item["actor"]);

        // the dependent owner is refused its own wallet history (D6)
        await Login(target, "Passw0rd1");

        await WalletHistory(status: 403);

        // an independent account sees its own (empty) history
        await Register("wal_indep05", "63", "Passw0rd1");
        await Login("wal_indep05", "Passw0rd1");

        var self = await WalletHistory();
        Assert.Equal("0", self["totalCount"]);

        // on-behalf view without target access is refused by LoadJobContext…
        await WalletHistory(target, status: 403);

        // …and a manager passes target access but is still refused the wallet
        // itself (Docs/20 §3: managers never see a subordinate's wallet)
        var manager = "wal_manager06";
        var subordinate = "wal_sub07";

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

            await InsertAccount(manager, PanelUserType.Manager);

            var manager_id = (await panel_user_repo.GetActiveUserId(manager))!.Value;

            await InsertAccount(subordinate, PanelUserType.Dependent, owner_id: manager_id);
        }

        await Login(manager, "Passw0rd1");

        await WalletHistory(subordinate, status: 403);
    }

    [Fact]
    public async Task WalletHistory_ServerSidePaging()
    {
        var owner = "wal_pager08";

        await Register(owner, "64", "Passw0rd1");

        using (var scope = ServiceProvider.CreateScope())
        {
            var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
            var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

            var id = (await panel_user_repo.GetActiveUserId(owner))!.Value;

            for (var i = 0; i < 23; i++)
            {
                await wallet_repo.Save(new WalletEntity
                {
                    UserId = id,
                    Amount = 1_000,
                    Direction = BalanceDirection.Credit,
                    Status = BalanceStatus.Completed,
                    Description = $"seed {i}",
                });
            }
        }

        await Login(owner, "Passw0rd1");

        var first = await WalletHistory();

        Assert.Equal("23", first["totalCount"]);
        Assert.Equal("2", first["totalPages"]);
        Assert.Equal(20, ParseItems(first).Count);

        var second = await WalletHistory(page: 2);

        Assert.Equal(3, ParseItems(second).Count);

        await WalletHistory(page: 0, status: 4);
    }
}
