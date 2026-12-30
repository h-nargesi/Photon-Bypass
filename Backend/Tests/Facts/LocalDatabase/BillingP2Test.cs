using FluentAssertions;
using PhotonBypass.Application.Billing;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class BillingP2Test : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "BillingP2";

    private static async Task<Dictionary<string, int>> GetTestAccountIds(IServiceProvider provider)
    {
        var user_repo = provider.GetRequiredService<IPanelUserRepository>();

        var alpha_id = await user_repo.GetActiveUserId("Alpha");
        var beta_id = await user_repo.GetActiveUserId("Beta");

        Assert.NotNull(alpha_id);
        Assert.NotNull(beta_id);

        return new Dictionary<string, int>
        {
            ["Alpha"] = alpha_id!.Value,
            ["Beta"] = beta_id!.Value,
        };
    }

    private static async Task<InvoiceEntity> InsertInvoice(IInvoiceRepository repo, int account_id,
        InvoiceKind kind = InvoiceKind.TopUp, int total = 700, InvoiceStatus status = InvoiceStatus.Pending)
    {
        var invoice = new InvoiceEntity
        {
            Code = await repo.GenerateNewInvoiceCode(),
            UserId = account_id,
            Kind = kind,
            Title = "T2-fresh",
            TotalPrice = total,
            WalletDeduction = 0,
            Payable = total,
            Status = status,
        };

        var inserted = await repo.Insert(invoice);

        Assert.Equal(1, inserted);

        return invoice;
    }

    [Fact]
    public async Task RegisterReceipt_CasAllowsOnlyOne()
    {
        using var scope_a = App.Services.CreateScope();
        await scope_a.Register<LocalDatabaseInitializer>(TestPackage, this);
        using var scope_b = App.Services.CreateScope();
        await scope_b.Register<LocalDatabaseInitializer>(TestPackage, this);

        var repo_a = scope_a.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var repo_b = scope_b.ServiceProvider.GetRequiredService<IInvoiceRepository>();

        var account_ids = await GetTestAccountIds(scope_a.ServiceProvider);
        var invoice = await InsertInvoice(repo_a, account_ids["Alpha"]);

        var first = repo_a.RegisterReceipt(invoice.Code, invoice.Payable, null, "first receipt");
        var second = repo_b.RegisterReceipt(invoice.Code, invoice.Payable, null, "second receipt");

        await Task.WhenAll(first, second);

        Assert.Equal(1, first.Result + second.Result);

        // the ordinary read carries existence only (Docs/15 D8): which text
        // won is read through the queue, like the admin does
        var result = await repo_a.GetByCode(invoice.Code);

        Assert.NotNull(result);
        Assert.Equal(InvoiceStatus.Verifying, result.Status);
        Assert.True(result.HasReceipt);
        Assert.Null(result.ReceiptText);

        var (rows, _) = await repo_a.Search(new ReceiptSearchFilter(), 1, 20);

        var row = Assert.Single(rows, r => r.Code == invoice.Code);
        Assert.Contains(row.ReceiptText, new[] { "first receipt", "second receipt" });

        // the class catalog is shared: end the review so this payer's later
        // issues are not held by the leftover Verifying invoice (Docs/52 D5)
        await repo_a.TransitionStatus(invoice.Code, InvoiceStatus.Verifying, InvoiceStatus.Failed);
    }

    [Fact]
    public async Task GetBalance_NeverCountsVerifying()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);

        // Docs/52 §0: a Verifying receipt has zero effect on the balance —
        // the seed's unreviewed 500 credit stays outside the counted set
        var alpha_balance = await wallet_repo.GetBalance(account_ids["Alpha"]);
        var beta_balance = await wallet_repo.GetBalance(account_ids["Beta"]);

        Assert.Equal(1000, alpha_balance);
        Assert.Equal(-300, beta_balance);
    }

    [Fact]
    public async Task TopUpReceipt_EditApproveAndReverse_AffectsBalanceExactlyOnce()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var user = await CreatePayer(provider);
        var job = provider.GetRequiredService<IJobContext>();
        var billing = provider.GetRequiredService<IBillingApplication>();
        var review = provider.GetRequiredService<IReceiptReviewApplication>();
        var invoices = provider.GetRequiredService<IInvoiceRepository>();
        var wallet = provider.GetRequiredService<IWalletRepository>();
        var history = provider.GetRequiredService<IHistoryRepository>();

        job.InjectJobContext(user.Id, user.Username, user.Username);
        var code = (await billing.IssueTopUp(500)).Data!.Value;

        await Assert.ThrowsAsync<UserException>(() => billing.RegisterReceipt(code, 499, null, null, null, "wrong amount"));
        await billing.RegisterReceipt(code, 500, null, null, null, "first evidence");
        await billing.EditReceipt(code, null, null, null, "replacement evidence");
        await Assert.ThrowsAsync<UserException>(() => billing.IssueTopUp(700));

        var verifying = await invoices.GetByCode(code);
        Assert.Equal(InvoiceStatus.Verifying, verifying!.Status);
        Assert.Equal(500, verifying.ReceiptAmount);
        Assert.Equal(0, await wallet.GetBalance(user.Id));
        Assert.Single(await wallet.GetTransactions(user.Id));
        var (rows, _) = await invoices.Search(new ReceiptSearchFilter { Status = InvoiceStatus.Verifying }, 1, 100);
        Assert.Equal("replacement evidence", Assert.Single(rows, row => row.Code == code).ReceiptText);

        var admin = await CreatePayer(provider, PanelUserType.Admin);
        job.InjectJobContext(admin.Id, admin.Username, admin.Username);
        await review.Approve(code);
        await Assert.ThrowsAsync<UserException>(() => review.Approve(code));
        Assert.Equal(InvoiceStatus.Completed, (await invoices.GetByCode(code))!.Status);
        Assert.Equal(500, await wallet.GetBalance(user.Id));

        await review.RejectApproved(code, "Duplicate bank transfer");
        await Assert.ThrowsAsync<UserException>(() => review.RejectApproved(code, "Duplicate bank transfer"));

        Assert.Equal(InvoiceStatus.Failed, (await invoices.GetByCode(code))!.Status);
        Assert.Equal(0, await wallet.GetBalance(user.Id));
        Assert.Equal(BalanceStatus.Failed, Assert.Single(await wallet.GetTransactions(user.Id)).Status);
        Assert.Single(await history.GetHistory(user.Id, null, null), row => row.Description!.Contains("Duplicate bank transfer"));
    }

    private static async Task<PanelUserEntity> CreatePayer(IServiceProvider provider, PanelUserType type = PanelUserType.Customer)
    {
        var user = new PanelUserEntity
        {
            Username = "p2" + Guid.NewGuid().ToString("N")[..10],
            Password = PasswordHasher.Hash("password"),
            Type = type,
        };
        await provider.GetRequiredService<IPanelUserRepository>().Save(user);
        return user;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Evaluate_RequiresBothBlockingCausesToClear(bool threshold_clears_first)
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var payer = await CreatePayer(provider);
        var users = provider.GetRequiredService<IPanelUserRepository>();
        payer.PersonalThreshold = 0;
        await users.Save(payer);
        var dependent = new PanelUserEntity
        {
            Username = payer.Username + "d",
            Password = payer.Password,
            Owner = payer.Id,
            Type = PanelUserType.Dependent,
        };
        await users.Save(dependent);

        var realm = new RealmEntity { Name = payer.Username, Title = "Finance blocking" };
        await provider.GetRequiredService<IRealmRepository>().Save(realm);
        var accounts = provider.GetRequiredService<IVpnAccountRepository>();
        var own = new VpnAccountEntity { UserId = payer.Id, RealmId = realm.Id, Username = payer.Username, VpnPassword = "vpn" };
        var inherited = new VpnAccountEntity { UserId = dependent.Id, RealmId = realm.Id, Username = dependent.Username, VpnPassword = "vpn" };
        await accounts.Save([own, inherited]);

        var wallet = provider.GetRequiredService<IWalletRepository>();
        var debit = new WalletEntity
        {
            UserId = payer.Id, Amount = 500, Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Rejected, Description = "Plan purchase",
        };
        await wallet.Save(debit);
        await provider.GetRequiredService<IRenewalRepository>().Save(new RenewalEntity
        {
            VpnAccountId = own.Id, WalletDebit = debit.Id, SimultaneousUser = 1, TimeLimitInDays = 30,
        });

        var blocking = provider.GetRequiredService<IFinancialBlockingService>();
        var blocked = await blocking.Evaluate([payer.Id]);
        Assert.Equal(2, blocked.BlockedAccounts.Count);

        if (threshold_clears_first)
        {
            payer.PersonalThreshold = -500;
            await users.Save(payer);
        }
        else
        {
            await wallet.SetRowsStatus([debit.Id], BalanceStatus.Rejected, BalanceStatus.Completed);
        }

        Assert.Empty((await blocking.Evaluate([payer.Id])).UnblockedAccounts);
        Assert.Equal(VpnAccountStatus.Blocked, (await accounts.GetAccount(own.Id))!.Status);
        Assert.Equal(VpnAccountStatus.Blocked, (await accounts.GetAccount(inherited.Id))!.Status);

        if (threshold_clears_first)
        {
            await wallet.SetRowsStatus([debit.Id], BalanceStatus.Rejected, BalanceStatus.Completed);
        }
        else
        {
            payer.PersonalThreshold = -500;
            await users.Save(payer);
        }

        Assert.Equal(2, (await blocking.Evaluate([payer.Id])).UnblockedAccounts.Count);
        Assert.Equal(VpnAccountStatus.Active, (await accounts.GetAccount(own.Id))!.Status);
        Assert.Equal(VpnAccountStatus.Active, (await accounts.GetAccount(inherited.Id))!.Status);
    }

    [Fact]
    public async Task Evaluate_TracksAnOlderPurchasePayer_WithoutReactivatingADeactivatedOwner()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var former_payer = await CreatePayer(provider);
        var owner = await CreatePayer(provider);
        var realm = new RealmEntity { Name = owner.Username, Title = "Finance historical payer" };
        await provider.GetRequiredService<IRealmRepository>().Save(realm);
        var accounts = provider.GetRequiredService<IVpnAccountRepository>();
        var account = new VpnAccountEntity
        {
            UserId = owner.Id, RealmId = realm.Id, Username = owner.Username, VpnPassword = "vpn",
        };
        await accounts.Save(account);

        var wallet = provider.GetRequiredService<IWalletRepository>();
        var debit = new WalletEntity
        {
            UserId = former_payer.Id, Amount = 500, Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Rejected, Description = "Plan purchase",
        };
        await wallet.Save(debit);
        await provider.GetRequiredService<IRenewalRepository>().Save(new RenewalEntity
        {
            VpnAccountId = account.Id, WalletDebit = debit.Id, SimultaneousUser = 1, TimeLimitInDays = 30,
        });

        var blocking = provider.GetRequiredService<IFinancialBlockingService>();
        Assert.Equal(account.Id, Assert.Single((await blocking.Evaluate([former_payer.Id])).BlockedAccounts).VpnAccountId);

        var users = provider.GetRequiredService<IPanelUserRepository>();
        owner.Status = PanelUserStatus.Deactivated;
        await users.Save(owner);
        await wallet.SetRowsStatus([debit.Id], BalanceStatus.Rejected, BalanceStatus.Completed);

        Assert.Empty((await blocking.Evaluate([former_payer.Id])).UnblockedAccounts);
        Assert.Equal(VpnAccountStatus.Blocked, (await accounts.GetAccount(account.Id))!.Status);

        owner.Status = PanelUserStatus.Active;
        await users.Save(owner);
        Assert.Equal(account.Id, Assert.Single((await blocking.Evaluate([former_payer.Id])).UnblockedAccounts).VpnAccountId);
    }

    [Fact]
    public async Task EffectiveThreshold_PersonalOverridesGroup()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var groups = provider.GetRequiredService<IUserGroupRepository>();
        var users = provider.GetRequiredService<IPanelUserRepository>();
        var account_ids = await GetTestAccountIds(provider);

        // the group floor −300 applies while no personal override is set
        var website = await groups.GetByCode(UserGroupEntity.WebsiteCode);
        website!.Threshold = -300;
        await groups.Save(website);

        var alpha = await users.GetUser("Alpha");
        alpha!.GroupId = website.Id;
        alpha.PersonalThreshold = null;
        await users.Save(alpha);

        Assert.Equal(-300, await groups.GetThresholdOfUser(account_ids["Alpha"]));

        // a set personal override wins over the group floor (Docs/51 §4)
        alpha.PersonalThreshold = -800;
        await users.Save(alpha);

        Assert.Equal(-800, await groups.GetThresholdOfUser(account_ids["Alpha"]));

        // clearing the override falls back to the group floor
        alpha.PersonalThreshold = null;
        await users.Save(alpha);

        Assert.Equal(-300, await groups.GetThresholdOfUser(account_ids["Alpha"]));

        // a user with no group answers NULL (the groupless admin semantics)
        var beta = await users.GetUser("Beta");
        beta!.GroupId = null;
        await users.Save(beta);

        Assert.Null(await groups.GetThresholdOfUser(account_ids["Beta"]));
    }

    [Fact]
    public async Task GetFinancialBlockingScope_FollowsTheThresholdAndCauses()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);

        // the scope is account-centric: give both users their account (the
        // BillingP2 catalog seeds no realm, so the test creates its own)
        var realm = new RealmEntity { Name = "T2R" + Guid.NewGuid().ToString("N")[..6], Title = "T2 scope" };
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();

        await scope.ServiceProvider.GetRequiredService<IRealmRepository>().Save(realm);

        await vpn_repo.Save(
        [
            new VpnAccountEntity { UserId = account_ids["Alpha"], RealmId = realm.Id, Username = "Alpha", VpnPassword = "vpn" },
            new VpnAccountEntity { UserId = account_ids["Beta"], RealmId = realm.Id, Username = "Beta", VpnPassword = "vpn" },
        ]);

        var groups = scope.ServiceProvider.GetRequiredService<IUserGroupRepository>();
        var users = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var website = await groups.GetByCode(UserGroupEntity.WebsiteCode);
        website!.Threshold = 0;
        await groups.Save(website);

        foreach (var name in new[] { "Alpha", "Beta" })
        {
            var user = await users.GetUser(name);
            user!.GroupId = website.Id;
            await users.Save(user);
        }

        // threshold 0: Beta (−300) is below the floor, Alpha (1000) is not —
        // the Verifying 500 of the seed never counts (Docs/52 §0)
        var sweep_zero = await wallet_repo.GetFinancialBlockingScope(null);

        Assert.Contains(sweep_zero, row => row.OwnerUserId == account_ids["Beta"] && row.BelowFloor && row.Blocked);
        Assert.Contains(sweep_zero, row => row.OwnerUserId == account_ids["Alpha"] && !row.BelowFloor && !row.Blocked);

        website.Threshold = -1000;
        await groups.Save(website);

        // threshold −1000: nobody is below, everybody stays ruled
        var sweep_deep = await wallet_repo.GetFinancialBlockingScope(null);

        Assert.DoesNotContain(sweep_deep, row => row.BelowFloor);
        Assert.Contains(sweep_deep, row => row.OwnerUserId == account_ids["Alpha"]);
        Assert.Contains(sweep_deep, row => row.OwnerUserId == account_ids["Beta"]);

        // the scoped read rules one payer and its dependents in (Docs/52 §6)
        var alpha_scope = await wallet_repo.GetFinancialBlockingScope([account_ids["Alpha"]]);

        Assert.DoesNotContain(alpha_scope, row => row.OwnerUserId == account_ids["Beta"]);
    }

    [Fact]
    public async Task Invoice_QuoteSnapshot_RoundTrips()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var user = (await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().GetUser("Alpha"))!;
        var code = await invoice_repo.GenerateNewInvoiceCode();

        // Docs/29: the quote is written once at issue time; NULL axes are
        // unlimited and must come back as NULL, never as 0. The burst twin
        // rides the same snapshot (Docs/37) and so does the first-auth twin
        // (Docs/39 D3) — an ordinary read must return both (ReadColumns),
        // never null them out: the settlement builds Renewal.FirstAuth from
        // this column alone
        Assert.Equal(1, await invoice_repo.Insert(new InvoiceEntity
        {
            Code = code,
            UserId = user.Id,
            Kind = InvoiceKind.Plan,
            Title = "50 گیگی و 100 روزه و اتصال نامحدود",
            TotalPrice = 230,
            Payable = 230,
            Action = "Alphat",
            Status = InvoiceStatus.Pending,
            PlanId = 1,
            QuoteUsers = null,
            QuoteDays = 100,
            QuoteTraffic = 50L * 1024 * 1024 * 1024,
            QuoteBandwidth = 40,
            QuoteBandwidthBurst = 80,
            QuoteStartsOnFirstAuth = true,
            QuoteActivationDeadlineDays = 30,
            ActorId = 99,
        }));

        var plain_code = await invoice_repo.GenerateNewInvoiceCode();

        Assert.Equal(1, await invoice_repo.Insert(new InvoiceEntity
        {
            Code = plain_code,
            UserId = user.Id,
            Kind = InvoiceKind.Plan,
            Title = "پلن بدون first-auth",
            TotalPrice = 230,
            Payable = 230,
            Action = "Alphat",
            Status = InvoiceStatus.Pending,
            PlanId = 1,
        }));

        var stored = (await invoice_repo.GetByCode(code))!;

        stored.Action.Should().Be("Alphat");
        stored.PlanId.Should().Be(1);
        stored.QuoteUsers.Should().BeNull();
        stored.QuoteDays.Should().Be((short?)100);
        stored.QuoteTraffic.Should().Be(50L * 1024 * 1024 * 1024);
        stored.QuoteBandwidth.Should().Be(40);
        stored.QuoteBandwidthBurst.Should().Be(80);
        stored.QuoteStartsOnFirstAuth.Should().BeTrue();
        stored.QuoteActivationDeadlineDays.Should().Be((short?)30);
        stored.ActorId.Should().Be(99);

        // an invoice issued without the flag (a non-fa plan, or one from
        // before the snapshot carried it) settles as a normal assigned plan
        var plain = (await invoice_repo.GetByCode(plain_code))!;
        plain.QuoteStartsOnFirstAuth.Should().NotHaveValue();
        plain.QuoteActivationDeadlineDays.Should().BeNull();
    }

    [Fact]
    public async Task TransitionStatus_Once()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);

        var invoice = await InsertInvoice(invoice_repo, account_ids["Alpha"]);

        var updated = await invoice_repo.TransitionStatus(invoice.Code, InvoiceStatus.Pending, InvoiceStatus.Canceled);

        Assert.Equal(1, updated);

        updated = await invoice_repo.TransitionStatus(invoice.Code, InvoiceStatus.Pending, InvoiceStatus.Canceled);

        Assert.Equal(0, updated);

        var result = await invoice_repo.GetByCode(invoice.Code);

        Assert.NotNull(result);
        Assert.Equal(InvoiceStatus.Canceled, result.Status);
    }

    [Fact]
    public async Task TransitionStatus_ParallelOnlyOne()
    {
        using var scope_a = App.Services.CreateScope();
        await scope_a.Register<LocalDatabaseInitializer>(TestPackage, this);
        using var scope_b = App.Services.CreateScope();
        await scope_b.Register<LocalDatabaseInitializer>(TestPackage, this);

        var repo_a = scope_a.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var repo_b = scope_b.ServiceProvider.GetRequiredService<IInvoiceRepository>();

        var account_ids = await GetTestAccountIds(scope_a.ServiceProvider);
        var invoice = await InsertInvoice(repo_a, account_ids["Alpha"]);

        var first = repo_a.TransitionStatus(invoice.Code, InvoiceStatus.Pending, InvoiceStatus.Canceled);
        var second = repo_b.TransitionStatus(invoice.Code, InvoiceStatus.Pending, InvoiceStatus.Canceled);

        await Task.WhenAll(first, second);

        Assert.Equal(1, first.Result + second.Result);

        var result = await repo_a.GetByCode(invoice.Code);

        Assert.NotNull(result);
        Assert.Equal(InvoiceStatus.Canceled, result.Status);
    }

    [Fact]
    public async Task GetByCodeOwner_FiltersByAccount()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);

        var invoice = await InsertInvoice(invoice_repo, account_ids["Alpha"]);

        var owner_invoice = await invoice_repo.GetByCodeOwner("Alpha", invoice.Code);

        Assert.NotNull(owner_invoice);
        Assert.Equal(account_ids["Alpha"], owner_invoice.UserId);

        var foreign_invoice = await invoice_repo.GetByCodeOwner("Beta", invoice.Code);

        Assert.Null(foreign_invoice);

        var missing_invoice = await invoice_repo.GetByCodeOwner("Alpha", 999999);

        Assert.Null(missing_invoice);
    }

    [Fact]
    public async Task RegisterReceipt_ImageStored()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);

        var invoice = await InsertInvoice(invoice_repo, account_ids["Alpha"]);

        var image = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

        var updated = await invoice_repo.RegisterReceipt(invoice.Code, invoice.Payable, image, null);

        Assert.Equal(1, updated);

        // the ordinary read keeps the blob out of the row (Docs/15 D8):
        // existence only — the bytes are served by the image endpoint alone
        var result = await invoice_repo.GetByCode(invoice.Code);

        Assert.NotNull(result);
        Assert.Equal(InvoiceStatus.Verifying, result.Status);
        Assert.Equal(invoice.Payable, result.ReceiptAmount);
        Assert.True(result.HasReceipt);
        Assert.NotNull(result.ReceiptAt);
        Assert.Null(result.ReceiptImage);
        Assert.Null(result.ReceiptText);

        Assert.Equal(image, await invoice_repo.GetReceiptImage(invoice.Code));

        // the class catalog is shared: a leftover Verifying invoice would
        // hold every later issue of this payer (Docs/52 D5) — end the review
        await invoice_repo.TransitionStatus(invoice.Code, InvoiceStatus.Verifying, InvoiceStatus.Failed);
    }

    [Fact]
    public async Task Insert_AdminCreditInvoices_StartCompletedWithTheirReceiptShape()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);
        var alpha_id = account_ids["Alpha"];

        var image = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 9, 8, 7 };

        // the bank deposit carries its evidence (Docs/53 §2.4)
        var deposit = new InvoiceEntity
        {
            Code = await invoice_repo.GenerateNewInvoiceCode(),
            UserId = alpha_id,
            Kind = InvoiceKind.BankDeposit,
            Title = "T2-deposit",
            TotalPrice = 400,
            WalletDeduction = 0,
            Payable = 400,
            Status = InvoiceStatus.Completed,
            ActorId = 999,
            ReceiptAmount = 400,
            ReceiptAt = DateTime.Now,
            ReceiptImage = image,
        };

        Assert.Equal(1, await invoice_repo.Insert(deposit));

        // the gift carries no receipt at all (Docs/53 §2.5)
        var gift = new InvoiceEntity
        {
            Code = await invoice_repo.GenerateNewInvoiceCode(),
            UserId = alpha_id,
            Kind = InvoiceKind.Gift,
            Title = "T2-gift",
            TotalPrice = 100,
            WalletDeduction = 0,
            Payable = 100,
            Status = InvoiceStatus.Completed,
            ActorId = 999,
        };

        Assert.Equal(1, await invoice_repo.Insert(gift));

        var deposit_row = await invoice_repo.GetByCode(deposit.Code);

        Assert.NotNull(deposit_row);
        Assert.Equal(InvoiceStatus.Completed, deposit_row.Status);
        Assert.True(deposit_row.HasReceipt);
        Assert.Equal(400, deposit_row.ReceiptAmount);
        Assert.Null(deposit_row.ReceiptImage);
        Assert.Equal(image, await invoice_repo.GetReceiptImage(deposit.Code));

        var gift_row = await invoice_repo.GetByCode(gift.Code);

        Assert.NotNull(gift_row);
        Assert.Equal(InvoiceStatus.Completed, gift_row.Status);
        Assert.False(gift_row.HasReceipt);
        Assert.Null(gift_row.ReceiptAmount);

        // the money-document queue lists the deposit through its evidence and
        // the gift through its kind (Docs/51 §1.4)
        var (rows, _) = await invoice_repo.Search(new ReceiptSearchFilter { Status = InvoiceStatus.Completed }, 1, 20);

        Assert.Contains(rows, r => r.Code == deposit.Code);
        Assert.Contains(rows, r => r.Code == gift.Code);

        // the receipt-amount equality CHECK backs the declared amount
        var mismatch = new InvoiceEntity
        {
            Code = await invoice_repo.GenerateNewInvoiceCode(),
            UserId = alpha_id,
            Kind = InvoiceKind.BankDeposit,
            Title = "T2-mismatch",
            TotalPrice = 400,
            WalletDeduction = 0,
            Payable = 400,
            Status = InvoiceStatus.Completed,
            ReceiptAmount = 399,
            ReceiptAt = DateTime.Now,
            ReceiptText = "text",
        };

        await Assert.ThrowsAnyAsync<Exception>(() => invoice_repo.Insert(mismatch));
    }

    [Fact]
    public async Task CancelOpenInvoices_CancelsEveryOpenInvoice_LeavesVerifying()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);
        var alpha_id = account_ids["Alpha"];

        // the class catalog is shared: earlier tests may leave open invoices
        // of the same payer — the delta is what this test added
        var open_before = (await invoice_repo.GetPendingByUser(alpha_id)).Count;

        await InsertInvoice(invoice_repo, alpha_id);
        await InsertInvoice(invoice_repo, alpha_id, kind: InvoiceKind.Plan);

        var bill = await InsertInvoice(invoice_repo, alpha_id, status: InvoiceStatus.Delivered);
        var verifying = await InsertInvoice(invoice_repo, alpha_id, status: InvoiceStatus.Verifying);
        var other = await InsertInvoice(invoice_repo, account_ids["Beta"], kind: InvoiceKind.Plan);

        var canceled = await invoice_repo.CancelOpenInvoices(alpha_id);

        // the single-open-invoice rule (Docs/52 D5): every unpaid open
        // invoice — Pending or a delivered bill, any kind — cancels
        Assert.Equal(open_before + 3, canceled);
        Assert.Empty(await invoice_repo.GetPendingByUser(alpha_id));
        Assert.Equal(InvoiceStatus.Canceled, (await invoice_repo.GetByCode(bill.Code))!.Status);

        // a Verifying receipt holds its evidence: it is not silently canceled
        var verifying_invoice = await invoice_repo.GetByCode(verifying.Code);

        Assert.NotNull(verifying_invoice);
        Assert.Equal(InvoiceStatus.Verifying, verifying_invoice.Status);

        // the class catalog is shared: end the review so this payer's later
        // issues are not held by the leftover Verifying invoice (Docs/52 D5)
        await invoice_repo.TransitionStatus(verifying.Code, InvoiceStatus.Verifying, InvoiceStatus.Failed);

        // another payer's invoice is out of scope
        var other_invoice = await invoice_repo.GetByCode(other.Code);

        Assert.NotNull(other_invoice);
        Assert.Equal(InvoiceStatus.Pending, other_invoice.Status);
    }

    [Fact]
    public async Task IssueTopUp_CancelsEveryOpenInvoice_AppLevel()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var user = await CreatePayer(scope.ServiceProvider);

        // an open plan invoice and an open top-up: the new issue cancels both
        await InsertInvoice(invoice_repo, user.Id);
        await InsertInvoice(invoice_repo, user.Id, kind: InvoiceKind.Plan);

        job_context.InjectJobContext(user.Id, user.Username, user.Username);

        var code = await billing_app.IssueTopUp(500);

        Assert.Equal(2, code.Code / 100);
        Assert.NotNull(code.Data);

        // the single-open-invoice rule (Docs/52 D5): one open invoice per
        // payer, any kind — the latest intent wins
        var pending = await invoice_repo.GetPendingByUser(user.Id);

        var top_up = Assert.Single(pending);

        Assert.Equal(code.Data!.Value, top_up.Code);
        Assert.Equal(InvoiceKind.TopUp, top_up.Kind);
        Assert.Equal(500, top_up.TotalPrice);
        Assert.Equal(500, top_up.Payable);
    }

    [Fact]
    public async Task SettleWallet_InsufficientBalance()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var account_ids = await GetTestAccountIds(scope.ServiceProvider);

        var beta_id = account_ids["Beta"];

        var invoice = await InsertInvoice(invoice_repo, beta_id, InvoiceKind.Plan, 400);

        job_context.InjectJobContext(beta_id, "Beta", "Beta");

        await Assert.ThrowsAsync<UserException>(() => billing_app.SettleWallet(invoice.Code));

        var result = await invoice_repo.GetByCode(invoice.Code);

        Assert.NotNull(result);
        Assert.Equal(InvoiceStatus.Pending, result.Status);
    }
}
