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

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the receipt-review SQL (Docs/15 review phase):
/// the counted-row rule of the balance aggregate, the conditional status
/// updates of the cascade, the purchase join, the receipt queue,
/// <c>SetStatusFrom</c> and the blob-free shape of the invoice reads.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class ReceiptReviewRepositoryTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "DbScenario";

    private sealed record PurchaseSeed(int UserId, string Username, int AccountA, int AccountB, WalletEntity DebitA1, WalletEntity DebitA2, WalletEntity DebitB);

    /// <summary>
    /// A payer with two VPN accounts and three purchases: 300 and 200 on
    /// account A, 500 on account B — inserted oldest first, so the newest
    /// purchase has the highest debit id. The package catalog is shared by
    /// every test of the class, so each seed takes a unique name.
    /// </summary>
    private static async Task<PurchaseSeed> SeedPurchasesAsync(IServiceProvider provider)
    {
        var name = "rc" + Guid.NewGuid().ToString("N")[..10];

        var user = new PanelUserEntity
        {
            Username = name,
            Password = PasswordHasher.Hash("password"),
            Type = PanelUserType.Customer,
        };

        await provider.GetRequiredService<IPanelUserRepository>().Save(user);

        var realm = (await provider.GetRequiredService<IRealmRepository>().FetchAllActiveRealm())[0];

        var account_a = new VpnAccountEntity { UserId = user.Id, RealmId = realm.Id, Username = name, VpnPassword = "vpn" };
        var account_b = new VpnAccountEntity { UserId = user.Id, RealmId = realm.Id, Username = name + "b", VpnPassword = "vpn" };

        await provider.GetRequiredService<IVpnAccountRepository>().Save([account_a, account_b]);

        var wallet_repo = provider.GetRequiredService<IWalletRepository>();

        var debit_a1 = new WalletEntity { UserId = user.Id, Amount = 300, Direction = BalanceDirection.Debit, Status = BalanceStatus.Completed, Description = "plan" };
        var debit_a2 = new WalletEntity { UserId = user.Id, Amount = 200, Direction = BalanceDirection.Debit, Status = BalanceStatus.Completed, Description = "plan" };
        var debit_b = new WalletEntity { UserId = user.Id, Amount = 500, Direction = BalanceDirection.Debit, Status = BalanceStatus.Completed, Description = "plan" };

        await wallet_repo.Save([debit_a1, debit_a2, debit_b]);

        await provider.GetRequiredService<IRenewalRepository>().Save(
        [
            new RenewalEntity { VpnAccountId = account_a.Id, WalletDebit = debit_a1.Id, SimultaneousUser = 1, TimeLimitInDays = 30 },
            new RenewalEntity { VpnAccountId = account_a.Id, WalletDebit = debit_a2.Id, SimultaneousUser = 1, TimeLimitInDays = 30 },
            new RenewalEntity { VpnAccountId = account_b.Id, WalletDebit = debit_b.Id, SimultaneousUser = 1, TimeLimitInDays = 30 },
        ]);

        return new PurchaseSeed(user.Id, name, account_a.Id, account_b.Id, debit_a1, debit_a2, debit_b);
    }

    private static async Task<WalletEntity> AddCreditAsync(IServiceProvider provider, int user_id, int amount, BalanceStatus status)
    {
        var credit = new WalletEntity
        {
            UserId = user_id,
            Amount = amount,
            Direction = BalanceDirection.Credit,
            Status = status,
            Description = "credit",
        };

        await provider.GetRequiredService<IWalletRepository>().Save(credit);

        return credit;
    }

    [Fact]
    public async Task Wallet_CountedRule_And_ConditionalStatusUpdates()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();

        var seed = await SeedPurchasesAsync(provider);

        // no receipt, no rejection: every Completed row counts, nothing else
        Assert.Equal(-1_000, await wallet_repo.GetBalance(seed.UserId));

        // a Verifying receipt never counts (Docs/52 §0): submitting evidence
        // has zero financial effect until the admin approves it
        await AddCreditAsync(provider, seed.UserId, 700, BalanceStatus.Verifying);

        Assert.Equal(-1_000, await wallet_repo.GetBalance(seed.UserId));

        // note 4 of the old rule is gone: even with no rejected purchase the
        // Verifying 700 stays outside the counted set; a rejected debit row
        // itself stays counted (D1)
        var revoked = await wallet_repo.SetRowsStatus([seed.DebitB.Id], BalanceStatus.Completed, BalanceStatus.Rejected);

        Assert.Equal(1, revoked);
        Assert.Equal(-1_000, await wallet_repo.GetBalance(seed.UserId));

        // the CAS never touches a row outside its from-status
        Assert.Equal(0, await wallet_repo.SetRowsStatus([seed.DebitB.Id], BalanceStatus.Completed, BalanceStatus.Rejected));
        Assert.Equal(1, await wallet_repo.SetRowsStatus([seed.DebitA1.Id, seed.DebitB.Id], BalanceStatus.Rejected, BalanceStatus.Completed));
        Assert.Equal(BalanceStatus.Completed, (await wallet_repo.GetTransactions(seed.UserId)).Single(w => w.Id == seed.DebitB.Id).Status);
        Assert.Equal(BalanceStatus.Completed, (await wallet_repo.GetTransactions(seed.UserId)).Single(w => w.Id == seed.DebitA1.Id).Status);
        Assert.Equal(-1_000, await wallet_repo.GetBalance(seed.UserId));

        // the per-invoice move is bound to the credit direction and its from-status
        var verifying_invoice = await InsertReceiptInvoiceAsync(provider, seed.UserId, 200);
        var verifying_row = await AddCreditAsync(provider, seed.UserId, 200, BalanceStatus.Verifying);
        verifying_row.InvoiceCode = verifying_invoice.Code;
        await wallet_repo.Save(verifying_row);

        Assert.Equal(-1_000, await wallet_repo.GetBalance(seed.UserId));

        Assert.Equal(1, await wallet_repo.SetInvoiceRowsStatus(verifying_invoice.Code, BalanceDirection.Credit,
            BalanceStatus.Verifying, BalanceStatus.Completed));
        Assert.Equal(0, await wallet_repo.SetInvoiceRowsStatus(verifying_invoice.Code, BalanceDirection.Credit,
            BalanceStatus.Verifying, BalanceStatus.Completed));
        Assert.Equal(0, await wallet_repo.SetInvoiceRowsStatus(verifying_invoice.Code, BalanceDirection.Debit,
            BalanceStatus.Completed, BalanceStatus.Rejected));
        Assert.Equal(BalanceStatus.Completed, (await wallet_repo.GetTransactions(seed.UserId)).Single(w => w.Id == verifying_row.Id).Status);
        Assert.Equal(BalanceStatus.Completed, (await wallet_repo.GetTransactions(seed.UserId)).Single(w => w.Id == seed.DebitA1.Id).Status);

        // −1000 spent + 700 (still Verifying) + 200 (now Completed): only the
        // approved 200 entered the counted set
        Assert.Equal(-800, await wallet_repo.GetBalance(seed.UserId));
    }

    [Fact]
    public async Task Wallet_BalancesAndThreshold_FollowTheCountedRule()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();

        var seed = await SeedPurchasesAsync(provider);

        var admin_id = await provider.GetRequiredService<IPanelUserRepository>().GetActiveUserId("admin");
        Assert.NotNull(admin_id);

        // admin: one Verifying credit, nothing else → it never counts, so the
        // admin stays absent from the counted-balance map
        await AddCreditAsync(provider, admin_id!.Value, 400, BalanceStatus.Verifying);

        // payer: one Verifying credit and one rejected purchase → the credit
        // never counted, the rejected debit row stays counted (D1)
        await AddCreditAsync(provider, seed.UserId, 700, BalanceStatus.Verifying);
        await wallet_repo.SetRowsStatus([seed.DebitB.Id], BalanceStatus.Completed, BalanceStatus.Rejected);

        var balances = await wallet_repo.GetBalances([seed.UserId, admin_id.Value, 999_999]);

        Assert.Single(balances);
        Assert.Equal(-1_000, balances[seed.UserId]);

        // threshold −1000: a manual debit takes the payer to −1500 (below), the admin (400) is not
        await wallet_repo.Save(new WalletEntity
        {
            UserId = seed.UserId,
            Amount = 500,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "manual debit",
        });

        var groups = provider.GetRequiredService<IUserGroupRepository>();
        var website = await groups.GetByCode(UserGroupEntity.WebsiteCode);
        website!.Threshold = -1_000;
        await groups.Save(website);

        var payer = await provider.GetRequiredService<IPanelUserRepository>().GetUser(seed.Username);
        payer!.GroupId = website.Id;
        await provider.GetRequiredService<IPanelUserRepository>().Save(payer);

        // the blocking scope flags the below-floor payer's accounts with the
        // cause union (Docs/52 §6): the rejected purchase marks account B,
        // the below-floor balance marks both; the groupless admin is outside
        var blocking_scope = (await wallet_repo.GetFinancialBlockingScope(null))
            .Where(row => row.OwnerUserId == seed.UserId).ToList();

        Assert.Equal(2, blocking_scope.Count);
        Assert.All(blocking_scope, row => Assert.True(row.BelowFloor));
        Assert.All(blocking_scope, row => Assert.True(row.Blocked));
        Assert.True(blocking_scope.Single(row => row.VpnAccountId == seed.AccountB).DirectCascade);
        Assert.False(blocking_scope.Single(row => row.VpnAccountId == seed.AccountA).DirectCascade);
        Assert.DoesNotContain(blocking_scope, row => row.OwnerUserId == admin_id.Value);
        Assert.Empty(await wallet_repo.GetBalances([]));
    }

    [Fact]
    public async Task Renewal_PurchasesAreNewestFirst_AndRejectedAccountsAreDetected()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var renewal_repo = provider.GetRequiredService<IRenewalRepository>();

        var seed = await SeedPurchasesAsync(provider);

        var completed = await renewal_repo.GetPurchasesByDebitStatus(seed.UserId, BalanceStatus.Completed);

        Assert.Equal([seed.DebitB.Id, seed.DebitA2.Id, seed.DebitA1.Id], completed.Select(p => p.DebitId).ToArray());
        Assert.Equal([500, 200, 300], completed.Select(p => p.Amount).ToArray());
        Assert.Equal([seed.AccountB, seed.AccountA, seed.AccountA], completed.Select(p => p.VpnAccountId).ToArray());
        Assert.All(completed, purchase =>
        {
            Assert.Equal(seed.UserId, purchase.OwnerUserId);
            Assert.Equal(VpnAccountStatus.Active, purchase.AccountStatus);
        });
        Assert.Equal(seed.Username + "b", completed[0].Username);

        // another payer's wallet never leaks into this payer's purchases
        Assert.Empty(await renewal_repo.GetPurchasesByDebitStatus(999_999, BalanceStatus.Completed));
        Assert.Empty(await renewal_repo.GetPurchasesByDebitStatus(seed.UserId, BalanceStatus.Rejected));

        // reject two purchases: the newest on each account
        await wallet_repo.SetRowsStatus([seed.DebitB.Id, seed.DebitA2.Id], BalanceStatus.Completed, BalanceStatus.Rejected);

        var rejected = await renewal_repo.GetPurchasesByDebitStatus(seed.UserId, BalanceStatus.Rejected);

        Assert.Equal([seed.DebitB.Id, seed.DebitA2.Id], rejected.Select(p => p.DebitId).ToArray());
        Assert.Equal([seed.AccountA, seed.AccountB], (await renewal_repo.GetAccountIdsWithRejectedPurchase([seed.AccountA, seed.AccountB])).Order().ToArray());
        Assert.Equal([seed.AccountA], await renewal_repo.GetAccountIdsWithRejectedPurchase([seed.AccountA, 999_999]));
        Assert.Empty(await renewal_repo.GetAccountIdsWithRejectedPurchase([]));
    }

    [Fact]
    public async Task VpnAccount_SetStatusFrom_MovesOnlyTheFromStatus()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var vpn_repo = provider.GetRequiredService<IVpnAccountRepository>();

        var seed = await SeedPurchasesAsync(provider);

        // Blocked replaces only Active: account B is suspended first
        await vpn_repo.SetStatus([seed.AccountB], VpnAccountStatus.Suspended);

        Assert.Equal(1, await vpn_repo.SetStatusFrom([seed.AccountA, seed.AccountB], VpnAccountStatus.Active, VpnAccountStatus.Blocked));
        Assert.Equal(VpnAccountStatus.Blocked, (await vpn_repo.GetAccount(seed.AccountA))!.Status);
        Assert.Equal(VpnAccountStatus.Suspended, (await vpn_repo.GetAccount(seed.AccountB))!.Status);

        // Active only from Blocked: the suspended account is not pulled along
        Assert.Equal(1, await vpn_repo.SetStatusFrom([seed.AccountA, seed.AccountB], VpnAccountStatus.Blocked, VpnAccountStatus.Active));
        Assert.Equal(VpnAccountStatus.Active, (await vpn_repo.GetAccount(seed.AccountA))!.Status);
        Assert.Equal(VpnAccountStatus.Suspended, (await vpn_repo.GetAccount(seed.AccountB))!.Status);
    }

    [Fact]
    public async Task Invoice_SearchFiltersReceipts_Paginates_AndKeepsTheImageOut()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var renewal_repo = provider.GetRequiredService<IRenewalRepository>();

        var seed = await SeedPurchasesAsync(provider);

        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };

        // three receipts on the payer + one pending invoice without a receipt
        var first = await InsertReceiptInvoiceAsync(provider, seed.UserId, 500);
        await invoice_repo.RegisterReceipt(first.Code, 500, jpeg, null);

        var second = await InsertReceiptInvoiceAsync(provider, seed.UserId, 600);
        await invoice_repo.RegisterReceipt(second.Code, 600, null, "second text");

        var third = await InsertReceiptInvoiceAsync(provider, seed.UserId, 700);
        await invoice_repo.RegisterReceipt(third.Code, 700, null, "third text");
        await invoice_repo.TransitionStatus(third.Code, InvoiceStatus.Verifying, InvoiceStatus.Failed);

        var pending = await InsertReceiptInvoiceAsync(provider, seed.UserId, 800);

        // a plan receipt whose renewal never ran: PlanNotDelivered (D10)
        var plan_code = await invoice_repo.GenerateNewInvoiceCode();
        var plan_receipt = new InvoiceEntity
        {
            Code = plan_code,
            UserId = seed.UserId,
            Kind = InvoiceKind.Plan,
            Title = "T-rc-plan",
            TotalPrice = 300,
            WalletDeduction = 0,
            Payable = 300,
            Status = InvoiceStatus.Pending,
        };

        Assert.Equal(1, await invoice_repo.Insert(plan_receipt));
        await invoice_repo.RegisterReceipt(plan_code, 300, null, "plan text");

        // the delivered twin: its credit row pays the renewal of account A
        var delivered_code = await invoice_repo.GenerateNewInvoiceCode();

        Assert.Equal(1, await invoice_repo.Insert(new InvoiceEntity
        {
            Code = delivered_code,
            UserId = seed.UserId,
            Kind = InvoiceKind.Plan,
            Title = "T-rc-delivered",
            TotalPrice = 300,
            WalletDeduction = 0,
            Payable = 300,
            Status = InvoiceStatus.Pending,
        }));

        await invoice_repo.RegisterReceipt(delivered_code, 300, null, "delivered text");

        var delivered_credit = await AddCreditAsync(provider, seed.UserId, 300, BalanceStatus.Verifying);

        delivered_credit.InvoiceCode = delivered_code;
        await wallet_repo.Save(delivered_credit);

        await renewal_repo.Save(new RenewalEntity
        {
            VpnAccountId = seed.AccountA,
            WalletDebit = seed.DebitA1.Id,
            WalletCredit = delivered_credit.Id,
            SimultaneousUser = 1,
            TimeLimitInDays = 30,
        });

        // default queue: the unreviewed receipts, oldest first
        var (verifying, verifying_total) = await invoice_repo.Search(new ReceiptSearchFilter { Status = InvoiceStatus.Verifying }, 1, 20);

        Assert.Equal(4, verifying_total);
        Assert.Equal([first.Code, second.Code, plan_code, delivered_code], verifying.Select(r => r.Code).ToArray());
        Assert.Equal(seed.Username, verifying[0].Username);
        Assert.Equal("", verifying[0].Fullname);
        Assert.Equal(InvoiceKind.TopUp, verifying[0].Kind);
        Assert.Equal(500, verifying[0].Payable);
        Assert.Equal(InvoiceStatus.Verifying, verifying[0].Status);
        Assert.NotNull(verifying[0].ReceiptAt);
        Assert.True(verifying[0].HasImage);
        Assert.Null(verifying[0].ReceiptText);
        Assert.False(verifying[0].PlanNotDelivered);

        Assert.False(verifying[1].HasImage);
        Assert.Equal("second text", verifying[1].ReceiptText);

        Assert.True(verifying[2].PlanNotDelivered);
        Assert.False(verifying[3].PlanNotDelivered);

        var (failed, failed_total) = await invoice_repo.Search(new ReceiptSearchFilter { Status = InvoiceStatus.Failed }, 1, 20);

        Assert.Equal(1, failed_total);
        Assert.Equal(third.Code, Assert.Single(failed).Code);

        var (all, all_total) = await invoice_repo.Search(new ReceiptSearchFilter(), 1, 20);

        Assert.Equal(5, all_total);

        // paging: two per page, the oldest first
        var (page_1, _) = await invoice_repo.Search(new ReceiptSearchFilter(), 1, 2);
        var (page_2, _) = await invoice_repo.Search(new ReceiptSearchFilter(), 2, 2);

        Assert.Equal([first.Code, second.Code], page_1.Select(r => r.Code).ToArray());
        Assert.Equal([third.Code, plan_code], page_2.Select(r => r.Code).ToArray());

        // the image endpoint answers the stored bytes; text-only and pending → null
        Assert.Equal(jpeg, await invoice_repo.GetReceiptImage(first.Code));
        Assert.Null(await invoice_repo.GetReceiptImage(second.Code));
        Assert.Null(await invoice_repo.GetReceiptImage(pending.Code));
        Assert.Null(await invoice_repo.GetReceiptImage(999_999));

        // the ordinary reads keep the blob out of the row too (Docs/15 D8,
        // 2026-12-04): HasReceipt derives from ReceiptAt and the receipt
        // columns stay null — only the image endpoint above serves bytes
        var by_owner = await invoice_repo.GetByCodeOwner(seed.Username, first.Code);

        Assert.NotNull(by_owner);
        Assert.True(by_owner.HasReceipt);
        Assert.Null(by_owner.ReceiptImage);
        Assert.Null(by_owner.ReceiptText);
        Assert.Equal(InvoiceStatus.Verifying, by_owner.Status);
        Assert.Equal(500, by_owner.Payable);

        var by_code = await invoice_repo.GetByCode(first.Code);

        Assert.NotNull(by_code);
        Assert.True(by_code.HasReceipt);
        Assert.Null(by_code.ReceiptImage);
        Assert.Null(by_code.ReceiptText);

        // the pending list reads the same blob-free shape
        var pending_row = (await invoice_repo.GetPendingByUser(seed.UserId))
            .Single(i => i.Code == pending.Code);

        Assert.False(pending_row.HasReceipt);
        Assert.Null(pending_row.ReceiptImage);
        Assert.Null(pending_row.ReceiptText);
    }

    private static async Task<InvoiceEntity> InsertReceiptInvoiceAsync(IServiceProvider provider, int user_id, int amount)
    {
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();

        var invoice = new InvoiceEntity
        {
            Code = await invoice_repo.GenerateNewInvoiceCode(),
            UserId = user_id,
            Kind = InvoiceKind.TopUp,
            Title = "T-rc-topup",
            TotalPrice = amount,
            WalletDeduction = 0,
            Payable = amount,
            Status = InvoiceStatus.Pending,
        };

        Assert.Equal(1, await invoice_repo.Insert(invoice));

        return invoice;
    }
}
