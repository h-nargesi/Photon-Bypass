using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.OutSource.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockOptions;
using PhotonBypass.Test.Mock.MockOutSource;
using PhotonBypass.Test.Mock.MockServerBridge;
using MikrotikUserModel = PhotonBypass.Mikrotik.Radius.Model.UserModel;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Admin receipt review and the debt cascade (Docs/15 review phase, amended
/// Docs/51 §3/§4): approve finalizes the credit and re-evaluates the
/// financial causes; reject refuses the evidence with zero money effect —
/// the cascade only runs when approved credit leaves. Real money restores
/// the revoked purchases oldest-first.
/// </summary>
public class ReceiptReviewTest : UnitLevelServiceInitializer
{
    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
    }

    private const int PayerId = 10;

    private const int AdminId = 99;

    /// <summary>Second VPN account of the payer (the seed owns "User10" only).</summary>
    private const int SecondAccountId = 101;

    private const string BlockedTitle = "مسدود";

    private const string DebtBlockedDescription = "اکانت به علت بدهی کیف پول مسدود شد.";

    private const string UnblockDescription = "علت مالی مسدودی برطرف شد؛ اکانت فعال شد.";

    private sealed record Purchase(int DebitId, int Amount, int AccountId, BalanceStatus Status = BalanceStatus.Completed);

    /// <summary>
    /// Seeds purchases of the payer: one debit row plus its renewal per
    /// purchase, newest = highest debit id (9001..). A later receipt credit
    /// gets an auto-id above the seed max, so it never reorders them.
    /// </summary>
    private static void UseGroupFloor(IServiceProvider provider, int? threshold)
    {
        var groups = provider.GetRequiredService<UserGroupRepositoryMoq>();

        if (provider.GetRequiredService<PanelUserRepositoryMoq>().Data.TryGetValue("User10", out var user))
        {
            // null = cleanup: the user leaves the group (the groupless are unruled)
            user.GroupId = threshold is { } value ? groups.Data[0].Id : null;

            if (threshold is { } set_value)
            {
                groups.Data[0].Threshold = set_value;
            }
        }
    }

    private static void SeedPurchases(IServiceProvider provider, params Purchase[] purchases)
    {
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var renewal_moq = provider.GetRequiredService<RenewalRepositoryMoq>();
        var vpn_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();

        vpn_moq.Data.Add(new VpnAccountEntity
        {
            Id = SecondAccountId,
            UserId = PayerId,
            RealmId = 1,
            Username = "User101",
            VpnPassword = "VpnPassword",
        });

        wallet_moq.Data[PayerId] = [.. purchases.Select(purchase => new WalletEntity
        {
            Id = purchase.DebitId,
            UserId = PayerId,
            Amount = purchase.Amount,
            Direction = BalanceDirection.Debit,
            Status = purchase.Status,
            Description = "plan",
        })];

        renewal_moq.Data.AddRange(purchases.Select((purchase, index) => new RenewalEntity
        {
            Id = 9000 + index,
            WalletDebit = purchase.DebitId,
            VpnAccountId = purchase.AccountId,
            TrafficLimit = 10,
        }));

        foreach (var purchase in purchases)
        {
            vpn_moq.Data.Single(account => account.Id == purchase.AccountId).Status =
                purchase.Status == BalanceStatus.Rejected ? VpnAccountStatus.Blocked : VpnAccountStatus.Active;
        }
    }

    /// <summary>A real-money credit on the payer's wallet (admin cash payment, mock id above the seed).</summary>
    private static int AddMoney(IServiceProvider provider, int amount)
    {
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        var row = new WalletEntity
        {
            Id = wallet_moq.Data.Values.SelectMany(x => x).Select(r => r.Id).DefaultIfEmpty(0).Max() + 1,
            UserId = PayerId,
            Amount = amount,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = "extra credit",
        };

        wallet_moq.Data[PayerId].Add(row);

        return row.Id;
    }

    private static int AddDebit(IServiceProvider provider, int amount)
    {
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        var row = new WalletEntity
        {
            Id = wallet_moq.Data.Values.SelectMany(x => x).Select(r => r.Id).DefaultIfEmpty(0).Max() + 1,
            UserId = PayerId,
            Amount = amount,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "manual debit",
        };

        wallet_moq.Data[PayerId].Add(row);

        return row.Id;
    }

    private static async Task<int> IssueTopUpAsync(IServiceProvider provider, int amount)
    {
        provider.GetRequiredService<IJobContext>().InjectJobContext(PayerId, "User10", "User10");

        return (await provider.GetRequiredService<IBillingApplication>().IssueTopUp(amount)).Data!.Value;
    }

    /// <summary>The payer issues a top-up and registers a text receipt on it.</summary>
    private static async Task<int> RegisterReceiptAsync(IServiceProvider provider, int amount)
    {
        var code = await IssueTopUpAsync(provider, amount);

        await provider.GetRequiredService<IBillingApplication>().RegisterReceipt(code, amount, null, null, null, "receipt text");

        return code;
    }

    /// <summary>The mandatory rejection reason of every review test (Docs/51 §1.5).</summary>
    private const string RejectionReason = "مغایرت مبلغ با واریز بانکی";

    private static void LoginAdmin(IServiceProvider provider)
    {
        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;
        provider.GetRequiredService<IJobContext>().InjectJobContext(AdminId, "User99", "User99");
    }

    private static WalletEntity WalletRow(IServiceProvider provider, int id) =>
        provider.GetRequiredService<WalletRepositoryMoq>().Data[PayerId].Single(row => row.Id == id);

    private static WalletEntity ReceiptCreditRow(IServiceProvider provider, int code) =>
        provider.GetRequiredService<WalletRepositoryMoq>().Data[PayerId].Single(row => row.InvoiceCode == code && row.Direction == BalanceDirection.Credit);

    private static VpnAccountStatus AccountStatus(IServiceProvider provider, int id) =>
        provider.GetRequiredService<VpnAccountRepositoryMoq>().Data.Single(account => account.Id == id).Status;

    private static List<HistoryEntity> DebtHistory(IServiceProvider provider) =>
        provider.GetRequiredService<HistoryRepositoryMoq>().Data.Where(history => history.Title == BlockedTitle).ToList();

    [Fact]
    public async Task Approve_FinalizesCreditAndWritesHistoryOnly()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();
        var social_moq = provider.GetRequiredService<SocialMediaServiceMoq>();
        var email_handler = provider.GetRequiredService<EmailHandlerMoq>();

        var code = await RegisterReceiptAsync(provider, 500);

        var social_calls = 0;
        social_moq.OnReceiptRejected += (_, _) => social_calls++;
        var emails = 0;
        email_handler.OnSend += _ => emails++;

        LoginAdmin(provider);

        var result = await provider.GetRequiredService<IReceiptReviewApplication>().Approve(code);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(InvoiceStatus.Completed, (await invoice_repo.GetByCode(code))!.Status);
        Assert.Equal(BalanceStatus.Completed, ReceiptCreditRow(provider, code).Status);
        Assert.Equal(500, await wallet_repo.GetBalance(PayerId));

        // D13: the approval is a History row only — no email, no social message
        var approval = Assert.Single(provider.GetRequiredService<HistoryRepositoryMoq>().Data, h => h.Description == "رسید تایید شد.");
        Assert.Equal(PayerId, approval.Target);
        Assert.Equal(EventCategory.Transaction, approval.Category);
        Assert.Equal(EventType.Information, approval.Type);
        Assert.Equal(500, approval.Price);
        Assert.Equal(0, social_calls);
        Assert.Equal(0, emails);
    }

    [Fact]
    public async Task Reject_BalanceStaysAboveFloor_OnlyRemovesTheCredit()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId));
        AddMoney(provider, 1_000);

        var code = await RegisterReceiptAsync(provider, 700);

        LoginAdmin(provider);

        var result = await provider.GetRequiredService<IReceiptReviewApplication>().Reject(code, RejectionReason);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal("رسید رد شد.", result.Message);

        Assert.Equal(InvoiceStatus.Failed, (await invoice_repo.GetByCode(code))!.Status);
        Assert.Equal(BalanceStatus.Failed, ReceiptCreditRow(provider, code).Status);

        // D1: the balance before the receipt is back; the purchase is untouched
        Assert.Equal(700, await wallet_repo.GetBalance(PayerId));
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));

        var rejection = Assert.Single(history_moq.Data, h => h.Description == $"رسید رد شد. دلیل: {RejectionReason}");
        Assert.Equal(PayerId, rejection.Target);
        Assert.Equal(EventType.Warning, rejection.Type);
        Assert.Equal(-700, rejection.Price);
        Assert.DoesNotContain(history_moq.Data, h => h.Description.Contains("باطل"));
        Assert.Empty(DebtHistory(provider));
    }

    [Fact]
    public async Task Reject_BeforeApproval_NeverRunsTheCascade()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        // oldest → newest: 300 (account A), 200 (account A), 500 (account B)
        SeedPurchases(provider,
            new Purchase(9001, 300, PayerId),
            new Purchase(9002, 200, PayerId),
            new Purchase(9003, 500, SecondAccountId));

        // 300 of real money against 1000 spent
        AddMoney(provider, 300);

        var code = await RegisterReceiptAsync(provider, 700);

        LoginAdmin(provider);

        var result = await provider.GetRequiredService<IReceiptReviewApplication>().Reject(code, RejectionReason);

        // Docs/51 §3: rejecting unreviewed evidence only refuses the payment —
        // no credit was ever counted, so nothing is revoked and no account moves
        Assert.Equal(2, result.Code / 100);
        Assert.Equal("رسید رد شد.", result.Message);

        Assert.Equal(InvoiceStatus.Failed, (await invoice_repo.GetByCode(code))!.Status);
        Assert.Equal(BalanceStatus.Failed, ReceiptCreditRow(provider, code).Status);

        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9002).Status);
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9003).Status);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, SecondAccountId));

        // the rejection returns nothing (D1): 1000 spent, 300 paid, 700 never arrived
        Assert.Equal(-700, await wallet_repo.GetBalance(PayerId));

        Assert.Equal(EventType.Warning, Assert.Single(history_moq.Data, h => h.Description == $"رسید رد شد. دلیل: {RejectionReason}").Type);
        Assert.DoesNotContain(history_moq.Data, h => h.Description.Contains("باطل"));
        Assert.Empty(DebtHistory(provider));
    }

    [Fact]
    public async Task Cascade_RevokesNewestPurchasesUntilTheShortfallIsCovered()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        // oldest → newest: 300 (account A), 200 (account A), 500 (account B)
        SeedPurchases(provider,
            new Purchase(9001, 300, PayerId),
            new Purchase(9002, 200, PayerId),
            new Purchase(9003, 500, SecondAccountId));

        // 300 of real money against 1000 spent: a shortfall of 700 to cover
        AddMoney(provider, 300);

        var result = await cascade.BlockForDebt(PayerId);

        // shortfall 700: newest 500, then 200 → 700 covered; the oldest stays
        Assert.Equal([9002, 9003], result.RevokedPurchases.Select(p => p.DebitId).Order().ToArray());
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9003).Status);
    }

    [Fact]
    public async Task Cascade_CrossingPurchaseIsRevokedWhole()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        // 400 of real money against 1000 spent: the shortfall is 600
        SeedPurchases(provider,
            new Purchase(9001, 300, PayerId),
            new Purchase(9002, 200, PayerId),
            new Purchase(9003, 500, SecondAccountId));

        AddMoney(provider, 400);

        var result = await cascade.BlockForDebt(PayerId);

        // shortfall 600: 500 alone is not enough, 500 + 200 = 700 crosses — the
        // 200 purchase is revoked whole (D2), the 300 one stays
        Assert.Equal([9002, 9003], result.RevokedPurchases.Select(p => p.DebitId).Order().ToArray());
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9003).Status);
    }

    [Fact]
    public async Task Cascade_ShortfallIgnoresVerifyingReceipts()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId), new Purchase(9002, 200, PayerId));

        // a second unreviewed receipt: the 1000 it claims must not shrink the
        // shortfall (Docs/52 §0 — a Verifying row never counts)
        var other_code = await IssueTopUpAsync(provider, 1_000);
        await provider.GetRequiredService<IBillingApplication>().RegisterReceipt(other_code, 1_000, null, null, null, "other receipt");

        var result = await cascade.BlockForDebt(PayerId);

        // balance −500 → shortfall 500 = everything there is; with the
        // Verifying 1000 counted the shortfall would be 100 and the 300
        // purchase would wrongly stay Completed
        Assert.Equal([9001, 9002], result.RevokedPurchases.Select(p => p.DebitId).Order().ToArray());
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);

        Assert.Equal(InvoiceStatus.Verifying, (await invoice_repo.GetByCode(other_code))!.Status);
        Assert.Equal(BalanceStatus.Verifying, ReceiptCreditRow(provider, other_code).Status);
    }

    [Fact]
    public async Task Cascade_ThresholdFloorZeroAndConfiguredNegative()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId));

        // a manual debit: balance −100 while the rule is off (T = 0)
        provider.GetRequiredService<WalletRepositoryMoq>().Data[PayerId].Add(new WalletEntity
        {
            Id = 9400,
            UserId = PayerId,
            Amount = 100,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "manual debit",
        });

        UseGroupFloor(provider, null);

        var result = await cascade.BlockForDebt(PayerId);

        Assert.Equal([9001], result.RevokedPurchases.Select(p => p.DebitId).ToArray());
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9001).Status);

        try
        {
            // a configured negative threshold: −100 is above −500, nothing to cover
            UseGroupFloor(provider, -500);
            WalletRow(provider, 9001).Status = BalanceStatus.Completed;

            result = await cascade.BlockForDebt(PayerId);

            Assert.Empty(result.RevokedPurchases);
            Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        }
        finally
        {
            UseGroupFloor(provider, null);
        }
    }

    [Fact]
    public async Task Cascade_DeactivatedPayer_KeepsTheFloorOfTheGroup()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();
        var panel_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId));

        // a manual debit: balance −100
        provider.GetRequiredService<WalletRepositoryMoq>().Data[PayerId].Add(new WalletEntity
        {
            Id = 9400,
            UserId = PayerId,
            Amount = 100,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "manual debit",
        });

        // the rule is off (T = 0): −100 is below the floor, the purchase goes
        UseGroupFloor(provider, null);

        var blocked = await cascade.BlockForDebt(PayerId);

        Assert.Equal([9001], blocked.RevokedPurchases.Select(p => p.DebitId).ToArray());

        try
        {
            // the panel user is deactivated while the group floor is −500:
            // −100 is above it, so the purchase comes back exactly as it would
            // for an active payer — the status must not turn the floor into 0
            UseGroupFloor(provider, -500);
            panel_moq.Data["User10"].Status = PanelUserStatus.Deactivated;

            var restored = await cascade.RestoreForCredit(PayerId);

            Assert.Equal([9001], restored.RestoredPurchases.Select(p => p.DebitId).ToArray());
            Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        }
        finally
        {
            panel_moq.Data["User10"].Status = PanelUserStatus.Active;
            UseGroupFloor(provider, null);
        }
    }

    [Fact]
    public async Task Cascade_BlockedReplacesActiveOnly()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var vpn_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        vpn_moq.Data.Add(new VpnAccountEntity { Id = 102, UserId = PayerId, RealmId = 1, Username = "User102", VpnPassword = "x" });
        vpn_moq.Data.Add(new VpnAccountEntity { Id = 103, UserId = PayerId, RealmId = 1, Username = "User103", VpnPassword = "x" });

        // balance −1000 covers exactly all three purchases
        SeedPurchases(provider,
            new Purchase(9001, 300, PayerId),
            new Purchase(9002, 200, 102),
            new Purchase(9003, 500, 103));

        vpn_moq.Data.Single(a => a.Id == 102).Status = VpnAccountStatus.Suspended;
        vpn_moq.Data.Single(a => a.Id == 103).Status = VpnAccountStatus.Deactivated;

        var result = await cascade.BlockForDebt(PayerId);

        // every purchase is revoked — the status transitions (Blocked
        // replaces only Active, D4) are the financial-blocking evaluation's
        Assert.Equal(3, result.RevokedPurchases.Count);
        Assert.Equal(VpnAccountStatus.Suspended, AccountStatus(provider, 102));
        Assert.Equal(VpnAccountStatus.Deactivated, AccountStatus(provider, 103));
    }

    [Fact]
    public async Task Cascade_BalanceAboveFloor_RevokesNothing()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId), new Purchase(9002, 200, PayerId));
        AddMoney(provider, 2_000);

        var result = await cascade.BlockForDebt(PayerId);

        Assert.Empty(result.RevokedPurchases);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));
    }

    [Fact]
    public async Task Cascade_CandidatesExhausted_RevokesEverythingItHas()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId), new Purchase(9002, 200, PayerId));

        // 1000 spent, 600 of it uncovered by any purchase: everything is revoked
        // and the remaining shortfall is left to the threshold rule
        AddDebit(provider, 500);

        var result = await cascade.BlockForDebt(PayerId);

        Assert.Equal(2, result.RevokedPurchases.Count);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);
    }

    [Fact]
    public async Task Restore_OldestFirst_KeepsTheNewestThatCoverTheShortfall()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var cascade = provider.GetRequiredService<IDebtCascadeService>();

        SeedPurchases(provider,
            new Purchase(9001, 300, PayerId, BalanceStatus.Rejected),
            new Purchase(9002, 200, PayerId, BalanceStatus.Rejected),
            new Purchase(9003, 500, SecondAccountId, BalanceStatus.Rejected));

        // strict balance −1000 + 400 = −600: A′ = 600, the newest 500 + 200 stay rejected
        AddMoney(provider, 400);

        var result = await cascade.RestoreForCredit(PayerId);

        Assert.Equal([9001], result.RestoredPurchases.Select(p => p.DebitId).ToArray());
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9003).Status);

        // account A still owns the rejected 9002: it stays blocked although
        // its older purchase came back (the financial-blocking evaluation, D5)
        Assert.Equal(VpnAccountStatus.Blocked, AccountStatus(provider, PayerId));
        Assert.Equal(VpnAccountStatus.Blocked, AccountStatus(provider, SecondAccountId));

        // enough money for everything: the remainder comes back
        AddMoney(provider, 600);

        result = await cascade.RestoreForCredit(PayerId);

        Assert.Equal([9002, 9003], result.RestoredPurchases.Select(p => p.DebitId).Order().ToArray());

        // nothing left to restore
        Assert.Empty((await cascade.RestoreForCredit(PayerId)).RestoredPurchases);
    }

    [Fact]
    public async Task Restore_ByAReceiptApproval_RestoresAndUnblocks()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var review = provider.GetRequiredService<IReceiptReviewApplication>();

        // a cascade-rejected purchase: the account starts Blocked
        SeedPurchases(provider, new Purchase(9001, 300, PayerId, BalanceStatus.Rejected));

        var approved_code = await RegisterReceiptAsync(provider, 500);

        Assert.Equal(-300, await wallet_repo.GetBalance(PayerId));

        LoginAdmin(provider);

        await review.Approve(approved_code);

        // the approved 500 restores the purchase (−300 + 500 ≥ 0) and the
        // account leaves Blocked once every cause cleared
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));
        Assert.Equal(200, await wallet_repo.GetBalance(PayerId));
    }

    [Fact]
    public async Task Reject_NotifiesByEmail_WithAmounts()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var email_handler = provider.GetRequiredService<EmailHandlerMoq>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId));
        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User10"].IsEmailValid = true;

        var code = await RegisterReceiptAsync(provider, 1_500);

        LoginAdmin(provider);

        EmailMessage? sent = null;
        email_handler.OnSend += mail => sent = mail;

        await provider.GetRequiredService<IReceiptReviewApplication>().Reject(code, RejectionReason);

        // email path: the payer has a validated email and no chat. Rejecting
        // unreviewed evidence blocks nothing, so the notice carries no
        // blocked-account line
        sent.Should().NotBeNull();
        sent!.ToAddress.Should().Be("user10@gmail.com");
        sent.Subject.Should().Contain("رد رسید");
        sent.HtmlBody.Should().Contain("1,500 تومان");
        sent.HtmlBody.Should().Contain(code.ToString());
        sent.HtmlBody.Should().NotContain("اکانت‌های مسدودشده:");
        sent.HtmlBody.Should().NotContain("{amount}");
        sent.HtmlBody.Should().NotContain("<!--if:");
        sent.PlainTextBody.Should().Contain("1,500 تومان");
        sent.PlainTextBody.Should().NotContain("اکانت‌های مسدودشده:");
    }

    [Fact]
    public async Task Reject_WithoutBlockedAccounts_StripsTheAccountsLine()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var email_handler = provider.GetRequiredService<EmailHandlerMoq>();
        var social_moq = provider.GetRequiredService<SocialMediaServiceMoq>();

        var code = await RegisterReceiptAsync(provider, 500);

        var payer = provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User10"];
        payer.TelegramChatId = 42;
        payer.IsEmailValid = true;
        social_moq.SupportsAccounts = true;

        LoginAdmin(provider);

        ReceiptRejectedNotice? notice = null;
        social_moq.OnReceiptRejected += (_, n) => notice = n;

        await provider.GetRequiredService<IReceiptReviewApplication>().Reject(code, RejectionReason);

        // no purchase to revoke: the rejected credit simply stops counting
        notice.Should().NotBeNull();
        notice!.BlockedUsernames.Should().BeEmpty();
        notice.Balance.Should().Be(0);

        // the same notice by email carries no empty accounts line
        EmailMessage? sent = null;
        email_handler.OnSend += mail => sent = mail;

        await provider.GetRequiredService<IEmailService>().SendReceiptRejected("User Ten", "user10@gmail.com", notice);

        sent.Should().NotBeNull();
        sent!.HtmlBody.Should().NotContain("اکانت‌های مسدودشده");
        sent.HtmlBody.Should().NotContain("<!--if:");
        sent.PlainTextBody.Should().NotContain("اکانت‌های مسدودشده");
        sent.PlainTextBody.Should().NotContain("<!--if:");
    }

    [Fact]
    public async Task Reject_SocialFirst_WithEmailFallback()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var social_moq = provider.GetRequiredService<SocialMediaServiceMoq>();
        var email_handler = provider.GetRequiredService<EmailHandlerMoq>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId));
        var payer = provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User10"];
        payer.TelegramChatId = 42;
        payer.IsEmailValid = true;
        social_moq.SupportsAccounts = true;

        var code = await RegisterReceiptAsync(provider, 1_500);

        LoginAdmin(provider);

        ReceiptRejectedNotice? notice = null;
        social_moq.OnReceiptRejected += (_, n) => notice = n;
        var emails = 0;
        email_handler.OnSend += _ => emails++;

        await provider.GetRequiredService<IReceiptReviewApplication>().Reject(code, RejectionReason);

        // social-first: the chat carries the notice, no email goes out.
        // Rejecting unreviewed evidence blocks nothing (Docs/51 §3)
        notice.Should().NotBeNull();
        notice!.Amount.Should().Be(1_500);
        notice.InvoiceCode.Should().Be(code);
        notice.Balance.Should().Be(-300);
        notice.BlockedUsernames.Should().BeEmpty();
        emails.Should().Be(0);

        // a dead chat falls back to the email (Docs/21 D5)
        var second_code = await RegisterReceiptAsync(provider, 2_000);
        social_moq.Setup(s => s.ReceiptRejected(It.IsAny<PanelUserEntity>(), It.IsAny<ReceiptRejectedNotice>()))
            .ThrowsAsync(new Exception("telegram down"));

        LoginAdmin(provider);

        var result = await provider.GetRequiredService<IReceiptReviewApplication>().Reject(second_code, RejectionReason);

        Assert.Equal(2, result.Code / 100);
        Assert.Equal(InvoiceStatus.Failed, (await provider.GetRequiredService<IInvoiceRepository>().GetByCode(second_code))!.Status);
        Assert.Equal(1, emails);
    }

    [Fact]
    public async Task Reject_RadiusOutage_DoesNotFailTheCommittedReview()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var server_moq = provider.GetRequiredService<ServerRepositoryMoq>();

        SeedPurchases(provider, new Purchase(9001, 300, PayerId));
        server_moq.Setup(x => x.GetAllActiveRadius()).ReturnsAsync(() => throw new Exception("radius down"));

        var code = await RegisterReceiptAsync(provider, 1_500);

        LoginAdmin(provider);

        var result = await provider.GetRequiredService<IReceiptReviewApplication>().Reject(code, RejectionReason);

        // the rows are committed; a reject touches no server at all — the
        // dataplane is only synced when a cause actually moved an account
        Assert.Equal(2, result.Code / 100);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));
        Assert.Empty(DebtHistory(provider));
    }

    [Fact]
    public async Task Block_PushesImmediateRadiusDeactivation()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var tik4_net_moq = provider.GetRequiredService<Tik4NetHandlerMoq>();
        var cascade = provider.GetRequiredService<IDebtCascadeService>();
        var blocking = provider.GetRequiredService<IFinancialBlockingService>();

        // User3's purchase (debit 3 → account 3) exists on the User-Manager mock
        var user_ids = tik4_net_moq.GetData<MikrotikUserModel>().ToDictionary(user => user.Id ?? string.Empty, user => user.Name);

        var disabled = false;
        tik4_net_moq.OnExecute += (command_text, parameters) =>
        {
            if (command_text != "/user-manager/user/set") return;

            var id = parameters.Where(parameter => parameter.Name == ".id").Select(parameter => parameter.Value).FirstOrDefault();

            if (id != null && user_ids.GetValueOrDefault(id) == "User3" && parameters.Any(parameter => parameter.Name == "disabled"))
            {
                disabled = true;
            }
        };

        // the repository steps of both services run inside the caller's
        // transaction; the radius sync is the post-commit half
        var revoked = await cascade.BlockForDebt(3);

        Assert.Single(revoked.RevokedPurchases);
        Assert.Equal(VpnAccountStatus.Active,
            provider.GetRequiredService<VpnAccountRepositoryMoq>().Data.Single(a => a.Username == "User3").Status);
        Assert.False(disabled, "the two-phase contract: nothing reaches the servers before the commit");

        var blocked = await blocking.Evaluate([3]);

        Assert.Equal(["User3"], blocked.BlockedAccounts.Select(account => account.Username).ToArray());
        Assert.Equal(VpnAccountStatus.Blocked,
            provider.GetRequiredService<VpnAccountRepositoryMoq>().Data.Single(a => a.Username == "User3").Status);

        await blocking.ApplyAfterCommit(blocked, "User99");

        Assert.True(disabled, "the block must reach the radius adapter right after the commit");
    }

    [Fact]
    public async Task Approve_AfterRejection_RestoresPurchasesAndUnblocksTheAccount()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var review = provider.GetRequiredService<IReceiptReviewApplication>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        // a cascade-rejected purchase: the account starts Blocked
        SeedPurchases(provider, new Purchase(9001, 300, PayerId, BalanceStatus.Rejected));
        var verifying_code = await RegisterReceiptAsync(provider, 2_000);

        Assert.Equal(-300, await wallet_repo.GetBalance(PayerId));

        LoginAdmin(provider);

        var result = await review.Approve(verifying_code);

        Assert.Equal(2, result.Code / 100);

        // D6: the approved money restores the revoked purchase; the account
        // leaves Blocked once every financial cause cleared (Q9)
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));
        Assert.Equal(1_700, await wallet_repo.GetBalance(PayerId));

        var unblocked = Assert.Single(history_moq.Data, h => h.Description == UnblockDescription);
        Assert.Equal(PayerId, unblocked.Target);
        Assert.Equal(PayerId, unblocked.VpnAccountId);
        Assert.Equal(EventCategory.Security, unblocked.Category);
        Assert.Equal(EventType.Information, unblocked.Type);
    }

    [Fact]
    public async Task Review_ApproveEvaluatesThePayer_RejectDoesNot()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var review = provider.GetRequiredService<IReceiptReviewApplication>();
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        var approved_code = await RegisterReceiptAsync(provider, 500);

        LoginAdmin(provider);

        wallet_moq.Invocations.Clear();

        (await review.Approve(approved_code)).Code.Should().Be(200);

        // the single-open-invoice rule sequences the second receipt behind
        // the first one's review (Docs/52 D5)
        var rejected_code = await RegisterReceiptAsync(provider, 700);

        LoginAdmin(provider);

        (await review.Reject(rejected_code, RejectionReason)).Code.Should().Be(200);

        // approval moved counted money — the causes were re-evaluated for the
        // payer; a rejection before approval moved none
        wallet_moq.Verify(repo => repo.GetFinancialBlockingScope(
            It.Is<IReadOnlyCollection<int>?>(ids => ids!.Count == 1 && ids.Contains(PayerId))), Times.Once);
    }

    [Fact]
    public async Task Adjust_CreditRestores_ADebitDoesNot()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();
        var wallet_app = provider.GetRequiredService<IWalletApplication>();

        // two cascade-rejected purchases (the account starts Blocked), the
        // balance −500 against a zero floor
        SeedPurchases(provider,
            new Purchase(9001, 300, PayerId, BalanceStatus.Rejected),
            new Purchase(9002, 200, PayerId, BalanceStatus.Rejected));

        provider.GetRequiredService<IJobContext>().InjectJobContext(AdminId, "User99", "User10");

        Assert.Equal(-500, await wallet_repo.GetBalance(PayerId));

        // a partial credit brings back the oldest purchase only
        (await wallet_app.Adjust(BalanceDirection.Credit, 300, "پرداخت حضوری")).Code.Should().Be(200);
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9001).Status);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);
        Assert.Equal(VpnAccountStatus.Blocked, AccountStatus(provider, PayerId));

        // a debit is never a restore trigger, even when it leaves enough money
        (await wallet_app.Adjust(BalanceDirection.Debit, 100, "تصحیح")).Code.Should().Be(200);
        Assert.Equal(BalanceStatus.Rejected, WalletRow(provider, 9002).Status);
        Assert.Equal(VpnAccountStatus.Blocked, AccountStatus(provider, PayerId));

        // back to the floor: the last purchase comes back and the account opens
        (await wallet_app.Adjust(BalanceDirection.Credit, 300, "پرداخت حضوری")).Code.Should().Be(200);
        Assert.Equal(BalanceStatus.Completed, WalletRow(provider, 9002).Status);
        Assert.Equal(VpnAccountStatus.Active, AccountStatus(provider, PayerId));
        Assert.Contains(provider.GetRequiredService<HistoryRepositoryMoq>().Data, h => h.Description == UnblockDescription);
        Assert.Equal(0, await wallet_repo.GetBalance(PayerId));
    }

    [Fact]
    public async Task AlreadyReviewedReceipt_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var review = provider.GetRequiredService<IReceiptReviewApplication>();
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();

        var code = await RegisterReceiptAsync(provider, 500);

        LoginAdmin(provider);

        await review.Approve(code);
        (await Assert.ThrowsAsync<UserException>(() => review.Approve(code))).UserMessage.Should().Contain("بررسی شده");
        await Assert.ThrowsAsync<UserException>(() => review.Reject(code, RejectionReason));

        var second = await RegisterReceiptAsync(provider, 500);

        LoginAdmin(provider);

        await review.Reject(second, RejectionReason);
        await Assert.ThrowsAsync<UserException>(() => review.Approve(second));

        // an invoice without a receipt is not reviewable at all
        var pending = await IssueTopUpAsync(provider, 500);

        LoginAdmin(provider);

        (await Assert.ThrowsAsync<UserException>(() => review.Approve(pending))).UserMessage.Should().Contain("رسیدی");
        Assert.Equal(InvoiceStatus.Pending, (await invoice_repo.GetByCode(pending))!.Status);
        await Assert.ThrowsAsync<UserException>(() => review.Approve(999_999));
    }

    [Fact]
    public async Task Review_IsAdminOnly()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var review = provider.GetRequiredService<IReceiptReviewApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();

        var code = await RegisterReceiptAsync(provider, 500);

        account_moq.Data["User5"].Type = PanelUserType.Manager;
        provider.GetRequiredService<IJobContext>().InjectJobContext(5, "User5", "User5");

        (await Assert.ThrowsAsync<UserException>(() => review.Reject(code, RejectionReason))).HttpCode.Should().Be(403);
        (await Assert.ThrowsAsync<UserException>(() => review.Approve(code))).HttpCode.Should().Be(403);
        (await Assert.ThrowsAsync<UserException>(() => review.GetReceipts(new ReceiptSearchFilter(), 1))).HttpCode.Should().Be(403);
        (await Assert.ThrowsAsync<UserException>(() => review.GetReceiptImage(code))).HttpCode.Should().Be(403);

        // the receipt is untouched
        Assert.Equal(InvoiceStatus.Verifying, (await provider.GetRequiredService<IInvoiceRepository>().GetByCode(code))!.Status);
    }

    [Fact]
    public async Task GetReceipts_FiltersPagesAndCarriesPayerBalances_WithoutTheImage()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var review = provider.GetRequiredService<IReceiptReviewApplication>();
        var invoice_repo = provider.GetRequiredService<IInvoiceRepository>();
        var wallet_repo = provider.GetRequiredService<IWalletRepository>();

        LoginAdmin(provider);

        // the single-open-invoice rule (Docs/52 D5) sequences the receipts:
        // each one is reviewed before the payer may issue the next
        var failed_code = await RegisterReceiptAsync(provider, 700);

        LoginAdmin(provider);
        await review.Reject(failed_code, RejectionReason);

        var completed_code = await RegisterReceiptAsync(provider, 600);

        LoginAdmin(provider);
        await review.Approve(completed_code);

        var image_code = await IssueTopUpAsync(provider, 500);
        await provider.GetRequiredService<IBillingApplication>().RegisterReceipt(image_code, 500, [0xFF, 0xD8, 0xFF, 0xE0], "r.jpg", "image/jpeg", null);

        // a plan receipt whose renewal never ran (no renewal is paid by it)
        provider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 777_000,
            UserId = PayerId,
            Kind = InvoiceKind.Plan,
            Title = "T-plan-undelivered",
            TotalPrice = 300,
            Payable = 300,
            Status = InvoiceStatus.Verifying,
            ReceiptAt = DateTime.Now,
        });

        LoginAdmin(provider);

        // default queue: the unreviewed receipts, oldest first
        var verifying = (await review.GetReceipts(new ReceiptSearchFilter { Status = InvoiceStatus.Verifying }, 1)).Data!;

        Assert.Equal(2, verifying.TotalCount);
        Assert.Equal(20, verifying.PageSize);
        Assert.Equal([image_code, 777_000], verifying.Items.Select(r => r.Code).ToArray());
        Assert.All(verifying.Items, row =>
        {
            Assert.Equal(InvoiceStatus.Verifying, row.Status);
            Assert.Equal("User10", row.Username);
            // the unreviewed 500 never counts (Docs/52 §0): only the
            // approved 600 is in the payer's balance
            Assert.Equal(600, row.Balance);
        });

        var with_image = verifying.Items[0];
        Assert.Equal(InvoiceKind.TopUp, with_image.Kind);
        Assert.True(with_image.HasImage);
        Assert.Null(with_image.ReceiptText);
        Assert.Equal(500, with_image.Payable);
        Assert.False(with_image.PlanNotDelivered);

        Assert.Equal(InvoiceKind.Plan, verifying.Items[1].Kind);
        Assert.True(verifying.Items[1].PlanNotDelivered);

        var failed = (await review.GetReceipts(new ReceiptSearchFilter { Status = InvoiceStatus.Failed }, 1)).Data!;
        Assert.Equal(failed_code, Assert.Single(failed.Items).Code);

        var completed = (await review.GetReceipts(new ReceiptSearchFilter { Status = InvoiceStatus.Completed }, 1)).Data!;
        Assert.Equal(completed_code, Assert.Single(completed.Items).Code);

        var all = (await review.GetReceipts(new ReceiptSearchFilter(), 1)).Data!;
        Assert.Equal(4, all.TotalCount);
        Assert.Equal(1, all.TotalPages);

        Assert.Empty((await review.GetReceipts(new ReceiptSearchFilter(), 2)).Data!.Items);
        await Assert.ThrowsAsync<UserException>(() => review.GetReceipts(new ReceiptSearchFilter(), 0));

        // the image endpoint answers the stored bytes with the sniffed type
        var (bytes, content_type) = await review.GetReceiptImage(image_code);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, bytes);
        Assert.Equal("image/jpeg", content_type);

        // the rejection returned nothing and the unreviewed 500 never counted:
        // the approved 600 is all the payer holds
        Assert.Null(await invoice_repo.GetReceiptImage(completed_code));
        Assert.Equal(600, await wallet_repo.GetBalance(PayerId));
    }

    [Fact]
    public void ReceiptImage_SniffsTheContentType()
    {
        ReceiptImage.Sniff([0xFF, 0xD8, 0xFF, 0xE0]).Should().Be("image/jpeg");
        ReceiptImage.Sniff([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]).Should().Be("image/png");
        ReceiptImage.Sniff([0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50]).Should().Be("image/webp");
        ReceiptImage.Sniff([0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45]).Should().Be(ReceiptImage.FallbackContentType);
        ReceiptImage.Sniff("%PDF-1.7"u8.ToArray()).Should().Be(ReceiptImage.FallbackContentType);
        ReceiptImage.Sniff([]).Should().Be(ReceiptImage.FallbackContentType);
    }
}
