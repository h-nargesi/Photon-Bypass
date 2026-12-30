using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.Application;

public class BillingApplicationTest : UnitLevelServiceInitializer
{
    // The settlement-failure trigger of the revert test: the renewal fails
    // inside the radius sync, after the wallet CAS. The old trigger — the
    // User Manager 25-multiple check — was removed with its bug (Docs/37).
    private readonly Mock<IAccountRadiusSyncService> radius_moq = new();

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        radius_moq
            .Setup(x => x.SyncUserAndActive(It.IsAny<VpnAccountEntity>(),
                It.Is<RenewalEntity>(r => r.TrafficLimit == 30 * StaticValues.BytesInGigLong)))
            .ThrowsAsync(new Exception("radius sync down"));

        builder.Services.AddLazyTransient(_ => radius_moq.Object);
    }

    [Fact]
    public async Task IssueTopUp_ValueBounds()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(99, "User99", "User99");

        // Toman bounds (Docs/35): positive values up to the 5M cap
        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueTopUp(0));
        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueTopUp(-5));
        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueTopUp(5_000_001));

        var result = await billing_app.IssueTopUp(500_000);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(InvoiceRepositoryMoq.StartCode + 1, result.Data);
    }

    [Fact]
    public async Task IssueTopUp_CancelsPreviousPending()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User99");

        var first = await billing_app.IssueTopUp(500);
        var second = await billing_app.IssueTopUp(800);

        Assert.NotEqual(first.Data, second.Data);

        var first_invoice = invoice_moq.Data.Single(i => i.Code == first.Data);
        var second_invoice = invoice_moq.Data.Single(i => i.Code == second.Data);

        Assert.Equal(InvoiceStatus.Canceled, first_invoice.Status);
        Assert.Equal(InvoiceStatus.Pending, second_invoice.Status);
        Assert.Equal(InvoiceKind.TopUp, second_invoice.Kind);
        Assert.Equal(800, second_invoice.TotalPrice);
        Assert.Equal(800, second_invoice.Payable);
    }

    [Fact]
    public async Task IssueTopUp_CancelsOpenInvoices_AndAVerifyingReceiptRefuses()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        // the user is mid-payment of a renewal and charges the wallet from
        // the header chip: the single-open-invoice rule cancels the purchase
        // intent — the latest intent wins (Docs/52 D5)
        var plan_code = (await billing_app.IssuePlanInvoice(180, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        var top_up_code = (await billing_app.IssueTopUp(500)).Data!.Value;

        Assert.Equal(InvoiceStatus.Canceled, invoice_moq.Data.Single(i => i.Code == plan_code).Status);
        Assert.Equal(InvoiceStatus.Pending, invoice_moq.Data.Single(i => i.Code == top_up_code).Status);

        // submitted evidence holds the payer's issues until the review lands
        await billing_app.RegisterReceipt(top_up_code, 500, null, null, null, "receipt text");

        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueTopUp(300));
        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.IssuePlanInvoice(300, "User2t|2u|120d|50g", "پلن تست"));

        Assert.Single(invoice_moq.Data, i => i.UserId == 2 && i.Status == InvoiceStatus.Verifying);
    }

    [Fact]
    public async Task GetInvoice_NegativeBalance_ShowsTheDebtLine()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(3, "User3", "User3");

        // User3 owes 800: the payable carries the debt next to the price
        // (IssuePlanInvoice_Netting), and the page explains it as its own
        // line instead of an unexplained bump (Docs/34 D6)
        var code = (await billing_app.IssuePlanInvoice(500, "User3t|2u|120d|50g", "پلن تست")).Data!.Value;

        var invoice = (await billing_app.GetInvoice(code)).Data!;

        Assert.Equal(1300, invoice.Payable);
        Assert.Equal(0, invoice.WalletDeduction);

        var debt_item = invoice.Items.Single(item => item.Title == "تسویه بدهی قبلی");
        Assert.Equal(800, debt_item.Value);
    }

    [Fact]
    public async Task IssuePlanInvoice_Netting()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(3, "User3", "User3");

        var negative_balance = await billing_app.IssuePlanInvoice(500, "User3t|2u|120d|50g", "پلن تست");

        var negative_invoice = invoice_moq.Data.Single(i => i.Code == negative_balance.Data);
        Assert.Equal(InvoiceKind.Plan, negative_invoice.Kind);
        Assert.Equal(0, negative_invoice.WalletDeduction);
        Assert.Equal(1300, negative_invoice.Payable);

        job_context.InjectJobContext(2, "User2", "User2");

        var rich = await billing_app.IssuePlanInvoice(800, "User2t|2u|120d|50g", "پلن تست");

        var rich_invoice = invoice_moq.Data.Single(i => i.Code == rich.Data);
        Assert.Equal(800, rich_invoice.WalletDeduction);
        Assert.Equal(-700, rich_invoice.Payable);
    }

    [Fact]
    public async Task GetInvoice_OwnershipByTarget()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssuePlanInvoice(800, "User2t|2u|120d|50g", "پلن تست")).Data;

        var invoice = (await billing_app.GetInvoice(code!.Value)).Data;

        Assert.NotNull(invoice);
        Assert.Equal(code, invoice.Code);
        Assert.Equal(InvoiceKind.Plan, invoice.Kind);
        Assert.Equal(800, invoice.TotalPrice);
        Assert.Equal(800, invoice.WalletDeduction);
        Assert.Equal(-700, invoice.Payable);
        Assert.Equal(await wallet_repo.GetBalance(2), invoice.WalletBalance);
        Assert.True(invoice.AllowWallet);
        Assert.False(invoice.HasReceipt);
        Assert.Single(invoice.CardInfo);
        Assert.Equal(2, invoice.Items.Length);
        Assert.Equal(800, invoice.Items[0].Value);
        Assert.Equal(-800, invoice.Items[1].Value);

        job_context.InjectJobContext(3, "User3", "User3");

        await Assert.ThrowsAsync<UserException>(() => billing_app.GetInvoice(code.Value));
    }

    [Fact]
    public async Task RegisterReceipt_Xor()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(99, "User99", "User99");

        var code = (await billing_app.IssueTopUp(500)).Data!.Value;
        var image = new byte[] { 1, 2, 3 };

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, image, "receipt.jpg", "image/jpeg", "some text"));

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, null, null, null, null));
    }

    [Fact]
    public async Task RegisterReceipt_ImageValidation()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(99, "User99", "User99");

        var code = (await billing_app.IssueTopUp(500)).Data!.Value;
        var image = new byte[] { 1, 2, 3 };

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, image, "receipt.gif", "image/gif", null));

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, image, "receipt.jpg", "text/html", null));

        var long_text = new string('x', 1001);

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, null, null, null, long_text));

        var big_image = new byte[2_097_153];

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, big_image, "receipt.jpg", "image/jpeg", null));
    }

    [Fact]
    public async Task RegisterReceipt_TopUp_CreditVerifying()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User99");

        var balance_before = await wallet_repo.GetBalance(99);

        var code = (await billing_app.IssueTopUp(500)).Data!.Value;

        var result = await billing_app.RegisterReceipt(code, 500, null, null, null, "receipt text");

        Assert.Equal(2, result.Code / 100);

        var invoice = invoice_moq.Data.Single(i => i.Code == code);
        Assert.Equal(InvoiceStatus.Verifying, invoice.Status);
        Assert.Equal("receipt text", invoice.ReceiptText);
        Assert.Equal(500, invoice.ReceiptAmount);
        Assert.NotNull(invoice.ReceiptAt);
        Assert.True(invoice.HasReceipt);

        var credit = (await wallet_repo.GetTransactions(99)).Single(w => w.InvoiceCode == code);
        Assert.Equal(BalanceDirection.Credit, credit.Direction);
        Assert.Equal(BalanceStatus.Verifying, credit.Status);
        Assert.Equal(500, credit.Amount);

        // Docs/52 §0: a Verifying receipt never counts — the balance is
        // unchanged until the admin approves it
        Assert.Equal(balance_before, await wallet_repo.GetBalance(99));

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, null, null, null, "second receipt"));
    }

    [Fact]
    public async Task RegisterReceipt_Plan_NeverRunsThePurchase()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User99");

        var balance_before = await wallet_repo.GetBalance(99);

        var code = (await billing_app.IssuePlanInvoice(180, "User99t|2u|120d|50g", "پلن تست")).Data!.Value;

        // a declared amount that differs from the invoice is refused: to pay
        // a different amount the payer cancels and issues a new invoice
        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 179, null, null, null, "receipt text"));

        var result = await billing_app.RegisterReceipt(code, 180, null, null, null, "receipt text");

        Assert.Equal(2, result.Code / 100);

        var credit = (await wallet_repo.GetTransactions(99)).Single(w => w.InvoiceCode == code && w.Direction == BalanceDirection.Credit);

        // Docs/52 §3 rule 1: submission is evidence awaiting review — no
        // purchase, no debit, no balance change, the invoice goes Verifying
        Assert.Null(await renewal_repo.GetByWalletCredit(credit.Id));

        Assert.Empty((await wallet_repo.GetTransactions(99)).Where(w => w.Direction == BalanceDirection.Debit && w.InvoiceCode == code));

        Assert.Equal(balance_before, await wallet_repo.GetBalance(99));

        Assert.Equal(InvoiceStatus.Verifying, invoice_moq.Data.Single(i => i.Code == code).Status);
    }

    [Fact]
    public async Task SettleWallet_Success()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssuePlanInvoice(180, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        var result = await billing_app.SettleWallet(code);

        Assert.Equal(2, result.Code / 100);

        // delivered and paid: the invoice records Completed, like the receipt
        // path — never left as canceled (Docs/34 D4)
        Assert.Equal(InvoiceStatus.Completed, invoice_moq.Data.Single(i => i.Code == code).Status);

        var debit = (await wallet_repo.GetTransactions(2)).Single(w => w.Direction == BalanceDirection.Debit && w.Amount == 180);

        Assert.Equal(BalanceStatus.Completed, debit.Status);
        Assert.Equal(code, debit.InvoiceCode);

        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        Assert.Contains(renewal_moq.Data, r => r.WalletDebit == debit.Id);

        Assert.Equal(1320, await wallet_repo.GetBalance(2));

        await Assert.ThrowsAsync<UserException>(() => billing_app.SettleWallet(code));
    }

    [Fact]
    public async Task SettleWallet_InsufficientBalance()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(3, "User3", "User3");

        var code = (await billing_app.IssuePlanInvoice(500, "User3t|2u|120d|50g", "پلن تست")).Data!.Value;

        await Assert.ThrowsAsync<UserException>(() => billing_app.SettleWallet(code));

        Assert.Equal(InvoiceStatus.Pending, invoice_moq.Data.Single(i => i.Code == code).Status);
    }

    [Fact]
    public async Task SettleWallet_RenewalFailure_RevertsToPending()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        // the push only runs for a grant that becomes the head (Docs/50 D8): end the current plan first
        foreach (var row in scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>().Data.Where(r => r.VpnAccountId == 2)) row.ExpirationDate = DateTime.Now.AddDays(-1);
        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>().Data[2].ExpirationDate = DateTime.Now.AddDays(-1);

        // the failing renewal's sync throws after the wallet CAS (the class
        // radius mock): the invoice must revert to pending, the debit must
        // roll back — and a valid invoice must still settle afterwards
        var code = (await billing_app.IssuePlanInvoice(140, "User2t|2u|120d|30g", "پلن تست")).Data!.Value;

        await Assert.ThrowsAsync<UserException>(() => billing_app.SettleWallet(code));

        var invoice = invoice_moq.Data.Single(i => i.Code == code);

        Assert.Equal(InvoiceStatus.Pending, invoice.Status);

        Assert.Empty((await wallet_repo.GetTransactions(2)).Where(w => w.Direction == BalanceDirection.Debit));

        Assert.Equal(1500, await wallet_repo.GetBalance(2));

        // After the revert the wallet is untouched: a fresh invoice settles fine.
        var valid_code = (await billing_app.IssuePlanInvoice(180, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        var result = await billing_app.SettleWallet(valid_code);

        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task SettleWallet_TopUpKind_Rejected()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssueTopUp(500)).Data!.Value;

        await Assert.ThrowsAsync<UserException>(() => billing_app.SettleWallet(code));

        Assert.Equal(InvoiceStatus.Pending, invoice_moq.Data.Single(i => i.Code == code).Status);
    }

    [Fact]
    public async Task SettleWallet_OwnershipByTarget()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssuePlanInvoice(180, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        job_context.InjectJobContext(3, "User3", "User3");

        await Assert.ThrowsAsync<UserException>(() => billing_app.SettleWallet(code));

        Assert.Equal(InvoiceStatus.Pending, invoice_moq.Data.Single(i => i.Code == code).Status);
    }

    [Fact]
    public async Task SettleWallet_ParallelOnSameAccount_OnlyOneSucceeds()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();
        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        job_context.InjectJobContext(2, "User2", "User2");

        // balance covers only one of the two settlements (2 x 230 debit vs 400 credit)
        wallet_moq.Data[2] =
        [
            new WalletEntity
            {
                Id = 901,
                UserId = 2,
                Amount = 400,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        var first = (await billing_app.IssuePlanInvoice(230, "User2t|2u|120d|75g", "پلن تست")).Data!.Value;
        var second = (await billing_app.IssuePlanInvoice(230, "User2t|2u|120d|75g", "پلن تست")).Data!.Value;

        // issuing the second invoice canceled the first one; bring it back to Pending
        await invoice_repo.TransitionStatus(first, InvoiceStatus.Canceled, InvoiceStatus.Pending);

        var successes = 0;
        var failures = 0;

        var tasks = new[] { first, second }.Select(async code =>
        {
            try
            {
                var result = await billing_app.SettleWallet(code);

                if (result.Code / 100 == 2)
                {
                    Interlocked.Increment(ref successes);
                }
            }
            catch (UserException)
            {
                Interlocked.Increment(ref failures);
            }
        });

        await Task.WhenAll(tasks);

        Assert.Equal(1, successes);
        Assert.Equal(1, failures);
        Assert.Equal(170, await wallet_repo.GetBalance(2));

        var codes = new[] { first, second }.ToHashSet();

        // the winner completed (Docs/34 D4), the loser reverted to pending
        Assert.Single(invoice_moq.Data.Where(i => codes.Contains(i.Code) && i.Status == InvoiceStatus.Completed));
        Assert.Single(invoice_moq.Data.Where(i => codes.Contains(i.Code) && i.Status == InvoiceStatus.Pending));
    }

    [Fact]
    public async Task GetInvoice_NotFound()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(99, "User99", "User99");

        await Assert.ThrowsAsync<UserException>(() => billing_app.GetInvoice(999999));
    }

    [Fact]
    public async Task RegisterReceipt_OwnershipByTarget()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssueTopUp(500)).Data!.Value;

        job_context.InjectJobContext(3, "User3", "User3");

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(code, 500, null, null, null, "stolen receipt"));

        Assert.Empty((await wallet_repo.GetTransactions(3)).Where(w => w.InvoiceCode == code));
        Assert.Empty((await wallet_repo.GetTransactions(2)).Where(w => w.InvoiceCode == code));
    }

    [Fact]
    public async Task RegisterReceipt_NotAwaitingReceipt()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var invoice_repo = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();

        job_context.InjectJobContext(2, "User2", "User2");

        // Plan invoice fully covered by wallet (payable <= 0) must not take a receipt.
        var covered_code = (await billing_app.IssuePlanInvoice(180, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(covered_code, 0, null, null, null, "receipt"));

        // Already-settled (Canceled) invoice must not take a receipt either.
        var topup_code = (await billing_app.IssueTopUp(500)).Data!.Value;

        await invoice_repo.TransitionStatus(topup_code, InvoiceStatus.Pending, InvoiceStatus.Canceled);

        await Assert.ThrowsAsync<UserException>(() =>
            billing_app.RegisterReceipt(topup_code, 500, null, null, null, "receipt"));
    }

    [Fact]
    public async Task RegisterReceipt_TextBoundary()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        job_context.InjectJobContext(99, "User99", "User99");

        var code = (await billing_app.IssueTopUp(500)).Data!.Value;

        var result = await billing_app.RegisterReceipt(code, 500, null, null, null, new string('x', 1000));

        Assert.Equal(2, result.Code / 100);

        Assert.Single((await wallet_repo.GetTransactions(99)).Where(w => w.InvoiceCode == code));
    }

    [Fact]
    public async Task RegisterReceipt_NeverRunsThePurchase_EvenWhenTheRenewalWouldRefuse()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User99");

        // a suspended account would refuse a renewal: submission must not
        // care — the evidence registers and the purchase runs at approval
        scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.Single(account => account.Username == "User99").Status = VpnAccountStatus.Suspended;

        var code = (await billing_app.IssuePlanInvoice(100, "User99t|2u|120d|50g", "پلن تست")).Data!.Value;

        var result = await billing_app.RegisterReceipt(code, 100, null, null, null, "receipt text");

        Assert.Equal(2, result.Code / 100);

        var invoice = invoice_moq.Data.Single(i => i.Code == code);
        Assert.Equal(InvoiceStatus.Verifying, invoice.Status);

        var credit = (await wallet_repo.GetTransactions(99)).Single(w => w.InvoiceCode == code && w.Direction == BalanceDirection.Credit);
        Assert.Equal(BalanceStatus.Verifying, credit.Status);
        Assert.Equal(100, credit.Amount);

        // the Verifying credit never counts (Docs/52 §0)
        Assert.Equal(0, await wallet_repo.GetBalance(99));

        Assert.Empty((await wallet_repo.GetTransactions(99)).Where(w => w.Direction == BalanceDirection.Debit));
    }

    [Fact]
    public async Task RegisterReceipt_DoesNotEvaluateThePayer()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(99, "User99", "User99");

        var plan_code = (await billing_app.IssuePlanInvoice(180, "User99t|2u|120d|50g", "پلن تست")).Data!.Value;

        (await billing_app.RegisterReceipt(plan_code, 180, null, null, null, "receipt text")).Code.Should().Be(200);

        // the verifying receipt of one payer holds that payer's issues only:
        // another payer's top-up flows untouched
        job_context.InjectJobContext(2, "User2", "User2");

        var top_up_code = (await billing_app.IssueTopUp(500)).Data!.Value;

        (await billing_app.RegisterReceipt(top_up_code, 500, null, null, null, "receipt text")).Code.Should().Be(200);

        // submission moves no counted money: there is nothing to re-evaluate
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        wallet_moq.Verify(repo => repo.GetFinancialBlockingScope(It.IsAny<IReadOnlyCollection<int>?>()), Times.Never);
    }

    [Fact]
    public async Task IssueBankDeposit_IssuesACompletedCreditWithEvidence()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User10");

        scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;

        var balance_before = await wallet_repo.GetBalance(10);

        var result = await billing_app.IssueBankDeposit(500, null, null, null, "bank receipt 1234");

        Assert.Equal(2, result.Code / 100);

        // the deposit starts Completed with its evidence attached (Docs/53 §2.4)
        var invoice = invoice_moq.Data.Single(i => i.Kind == InvoiceKind.BankDeposit);
        Assert.Equal(InvoiceStatus.Completed, invoice.Status);
        Assert.Equal(10, invoice.UserId);
        Assert.Equal(99, invoice.ActorId);
        Assert.Equal(500, invoice.Payable);
        Assert.Equal(500, invoice.ReceiptAmount);
        Assert.NotNull(invoice.ReceiptAt);
        Assert.Equal("bank receipt 1234", invoice.ReceiptText);

        // the credit is counted at once
        var credit = (await wallet_repo.GetTransactions(10)).Single(w => w.InvoiceCode == invoice.Code);
        Assert.Equal(BalanceDirection.Credit, credit.Direction);
        Assert.Equal(BalanceStatus.Completed, credit.Status);
        Assert.Equal(500, credit.Amount);
        Assert.Equal(balance_before + 500, await wallet_repo.GetBalance(10));

        // real money: the causes were re-evaluated for the payer
        wallet_moq.Verify(repo => repo.GetFinancialBlockingScope(
            It.Is<IReadOnlyCollection<int>?>(ids => ids!.Count == 1 && ids.Contains(10))), Times.Once);

        Assert.Contains(history_moq.Data, h => h.Target == 10 && h.Description == "واریز بانکی ثبت شد." && h.Price == 500);
    }

    [Fact]
    public async Task IssueBankDeposit_RequiresEvidenceAmountAndAdmin()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(99, "User99", "User10");

        scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;

        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueBankDeposit(500, null, null, null, null));
        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueBankDeposit(0, null, null, null, "text"));
        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueBankDeposit(5_000_001, null, null, null, "text"));

        // only the admin records a bank deposit
        job_context.InjectJobContext(10, "User10", "User10");

        (await Assert.ThrowsAsync<UserException>(() =>
            billing_app.IssueBankDeposit(500, null, null, null, "text"))).HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task IssueGift_IssuesCountedCreditWithoutAReceipt()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var invoice_moq = scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User10");

        scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;

        var balance_before = await wallet_repo.GetBalance(10);

        var result = await billing_app.IssueGift(300);

        Assert.Equal(2, result.Code / 100);

        var invoice = invoice_moq.Data.Single(i => i.Kind == InvoiceKind.Gift);
        Assert.Equal(InvoiceStatus.Completed, invoice.Status);
        Assert.Equal(300, invoice.Payable);

        // a Gift carries no receipt at all (Docs/53 §2.5)
        Assert.Null(invoice.ReceiptAt);
        Assert.Null(invoice.ReceiptAmount);
        Assert.False(invoice.HasReceipt);

        Assert.Equal(balance_before + 300, await wallet_repo.GetBalance(10));

        Assert.Contains(history_moq.Data, h => h.Target == 10 && h.Description == "هدیه ثبت شد." && h.Price == 300);

        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueGift(0));
    }

    [Fact]
    public async Task IssueGift_IsExemptFromTheOpenInvoiceLock()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        // the payer holds submitted, unreviewed evidence: user-issued kinds
        // refuse, the admin credits do not (Docs/52 D5)
        job_context.InjectJobContext(10, "User10", "User10");
        var code = (await billing_app.IssueTopUp(500)).Data!.Value;
        await billing_app.RegisterReceipt(code, 500, null, null, null, "receipt text");

        job_context.InjectJobContext(99, "User99", "User10");

        scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;

        (await billing_app.IssueGift(300)).Code.Should().Be(200);
        (await billing_app.IssueBankDeposit(200, null, null, null, "bank text")).Code.Should().Be(200);

        // the user-issued kinds still refuse: the payer's own issue is held
        job_context.InjectJobContext(10, "User10", "User10");

        await Assert.ThrowsAsync<UserException>(() => billing_app.IssueTopUp(100));
    }

    [Fact]
    public async Task SettleWallet_EvaluatesThePayer()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssuePlanInvoice(180, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        (await billing_app.SettleWallet(code)).Code.Should().Be(200);

        // the debit re-evaluated the financial causes for exactly this payer
        wallet_moq.Verify(repo => repo.GetFinancialBlockingScope(
            It.Is<IReadOnlyCollection<int>?>(ids => ids!.Count == 1 && ids.Contains(2))), Times.Once);
    }

    [Fact]
    public async Task IssueTopUp_RecordsHistory()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        job_context.InjectJobContext(99, "User99", "User99");

        await billing_app.IssueTopUp(500);

        var entry = history_moq.Data.SingleOrDefault(h =>
            h.Target == 99 && h.Title == "مالی" && h.Description == "فاکتور صادر شد.");

        Assert.NotNull(entry);
        Assert.Equal(500, entry.Price);
    }

    [Fact]
    public async Task SelfFinancialEndpoints_DependentSelfUser_AreForbidden()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(11, "DependentUser11", "DependentUser11");

        Func<Task> top_up = () => billing_app.IssueTopUp(500);
        Func<Task> get_invoice = () => billing_app.GetInvoice(100001);
        Func<Task> settle = () => billing_app.SettleWallet(100001);
        Func<Task> receipt = () => billing_app.RegisterReceipt(100001, 500, null, null, null, "receipt");

        (await top_up.Should().ThrowAsync<UserException>()).Which.HttpCode.Should().Be(403);
        (await get_invoice.Should().ThrowAsync<UserException>()).Which.HttpCode.Should().Be(403);
        (await settle.Should().ThrowAsync<UserException>()).Which.HttpCode.Should().Be(403);
        (await receipt.Should().ThrowAsync<UserException>()).Which.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task GetInvoice_OnBehalfView_DoesNotLeakTargetWallet()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();

        job_context.InjectJobContext(2, "User2", "User2");

        var code = (await billing_app.IssuePlanInvoice(800, "User2t|2u|120d|50g", "پلن تست")).Data!.Value;

        // manager view of the target's invoice: wallet fields must stay empty
        job_context.InjectJobContext(99, "User99", "User2");

        var invoice = (await billing_app.GetInvoice(code)).Data;

        Assert.NotNull(invoice);
        Assert.Equal(0, invoice.WalletBalance);
        Assert.False(invoice.AllowWallet);

        // self view keeps the wallet fields
        job_context.InjectJobContext(2, "User2", "User2");

        invoice = (await billing_app.GetInvoice(code)).Data;

        Assert.NotNull(invoice);
        Assert.Equal(1500, invoice.WalletBalance);
        Assert.True(invoice.AllowWallet);
    }

    [Fact]
    public async Task SettleWallet_OnBehalf_DebitsPayerAndRenewsTarget()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var billing_app = scope.ServiceProvider.GetRequiredService<IBillingApplication>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        // User99 (manager) renews User2's plan from its own wallet — a
        // Toman-scale wallet that covers the website plan price (Docs/35)
        job_context.InjectJobContext(99, "User99", "User2");

        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 901,
                UserId = 99,
                Amount = 1_500_000,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        var renewals_before = renewal_moq.Data.Count;

        // the renewal stacks on User2's VPN account (Docs/22 D5)
        var user2_account_id = vpn_account_moq.Data.Single(account => account.Username == "User2").Id;

        var code = (await plan_app.Renewal(user2_account_id, 2, 120, 25, null)).Data!.InvoiceCode!.Value;

        // the payer's invoice is visible only in the payer's own view
        job_context.InjectJobContext(99, "User99", "User99");

        var settle_result = await billing_app.SettleWallet(code);

        Assert.Equal(2, settle_result.Code / 100);

        var debit = wallet_moq.Data[99].Single(w => w.Direction == BalanceDirection.Debit);
        Assert.Equal(code, debit.InvoiceCode);

        Assert.Empty(wallet_moq.Data[2].Where(w => w.Direction == BalanceDirection.Debit));
        Assert.Equal(1_500_000 - debit.Amount, await wallet_repo.GetBalance(99));
        Assert.Equal(1500, await wallet_repo.GetBalance(2));

        // renewal + plan application stay on the target
        Assert.Equal(renewals_before + 1, renewal_moq.Data.Count);
        Assert.Contains(renewal_moq.Data, r => r.VpnAccountId == user2_account_id && r.WalletDebit == debit.Id);

        // financial history row on the payer, renewal row on the target
        Assert.Contains(history_moq.Data, h => h.Target == 99 && h.Description == "از حساب کم شد.");
        Assert.Contains(history_moq.Data, h => h.Target == 2 && h.Category == EventCategory.Renewal);
    }
}
