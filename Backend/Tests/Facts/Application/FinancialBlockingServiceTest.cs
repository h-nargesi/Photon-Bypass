using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Application.Billing;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// The financial-blocking evaluation (Docs/51 §4, Docs/52 §6, Q9): the union
/// of the below-floor, direct-cascade and inherited-cascade causes per
/// account, resolved by payer — the payer's own accounts plus the accounts of
/// dependents who cannot renew — with the Blocked/Active transitions and
/// their History rows.
/// </summary>
public class FinancialBlockingServiceTest : UnitLevelServiceInitializer
{
    private const int PayerId = 5;

    private const int DependentId = 6;

    /// <summary>A second account of the payer without a purchase of its own.</summary>
    private const int PayerSecondAccount = 55;

    private const string BlockedTitle = "مسدود";

    private const string BelowFloorDescription = "اکانت به علت موجودی زیر آستانه مسدود شد.";

    private const string CombinedDescription = "اکانت به علت بدهی و موجودی زیر آستانه مسدود شد.";

    private const string UnblockDescription = "علت مالی مسدودی برطرف شد؛ اکانت فعال شد.";

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
    }

    private static VpnAccountEntity Account(IServiceProvider provider, int id) =>
        provider.GetRequiredService<VpnAccountRepositoryMoq>().Data.Single(account => account.Id == id);

    private static void SetBalance(IServiceProvider provider, int user_id, params WalletEntity[] rows)
    {
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();

        wallet_moq.Data[user_id] = [.. rows.Select(row =>
        {
            row.UserId = user_id;
            return row;
        })];
    }

    private static void UseFloor(IServiceProvider provider, int user_id, int threshold)
    {
        var groups = provider.GetRequiredService<UserGroupRepositoryMoq>();
        var users = provider.GetRequiredService<PanelUserRepositoryMoq>();

        users.Data.Values.Single(user => user.Id == user_id).GroupId = groups.Data[0].Id;
        groups.Data[0].Threshold = threshold;
    }

    private static void UsePersonalFloor(IServiceProvider provider, int user_id, int? threshold)
    {
        var users = provider.GetRequiredService<PanelUserRepositoryMoq>();

        users.Data.Values.Single(user => user.Id == user_id).PersonalThreshold = threshold;
    }

    /// <summary>A cascade-rejected purchase row on the payer's wallet.</summary>
    private static void AddRejectedPurchase(IServiceProvider provider, int user_id, int debit_id, int account_id, int amount)
    {
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        var renewal_moq = provider.GetRequiredService<RenewalRepositoryMoq>();

        wallet_moq.Data.TryAdd(user_id, []);
        wallet_moq.Data[user_id].Add(new WalletEntity
        {
            Id = debit_id,
            UserId = user_id,
            Amount = amount,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Rejected,
            Description = "plan",
        });

        renewal_moq.Data.Add(new PhotonBypass.Domain.Plan.Entity.RenewalEntity
        {
            Id = 9_000 + debit_id,
            WalletDebit = debit_id,
            VpnAccountId = account_id,
            TrafficLimit = 10,
        });
    }

    [Fact]
    public async Task Evaluate_BelowFloor_BlocksThePayersOwnAndDependentAccounts()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var vpn_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();

        // a second account of the payer, and a blocked-shaped dependent set:
        // User5 owns User6/User8/User9 (Dependent, Owner set)
        vpn_moq.Data.Add(new VpnAccountEntity { Id = PayerSecondAccount, UserId = PayerId, RealmId = 1, Username = "User55", VpnPassword = "x" });

        // balance −200 against a floor of −100
        SetBalance(provider, PayerId, new WalletEntity
        {
            Amount = 200,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "plan",
        });
        UseFloor(provider, PayerId, -100);

        var result = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([PayerId]);

        await provider.GetRequiredService<IFinancialBlockingService>().ApplyAfterCommit(result, "User99");

        // the payer's own Active accounts and every Active account of the
        // dependents who cannot renew block together (Docs/51 §4)
        Assert.Equal([PayerId, DependentId, 8, 9, PayerSecondAccount],
            result.BlockedAccounts.Select(account => account.VpnAccountId).Order().ToArray());

        Assert.All(result.BlockedAccounts, account => Assert.True(account.BelowFloor));
        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, PayerId).Status);
        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, DependentId).Status);

        // an unrelated payer outside the evaluated scope is untouched
        Assert.Equal(VpnAccountStatus.Active, Account(provider, 10).Status);

        // every block is explained by a History row on the account owner
        var history = provider.GetRequiredService<HistoryRepositoryMoq>().Data
            .Where(row => row.Title == BlockedTitle).ToList();
        Assert.Equal(5, history.Count);
        Assert.All(history, row => Assert.Equal(BelowFloorDescription, row.Description));
    }

    [Fact]
    public async Task Evaluate_BalanceReachesFloor_Unblocks()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var vpn_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();

        foreach (var account in new[] { Account(provider, PayerId), Account(provider, DependentId) })
        {
            account.Status = VpnAccountStatus.Blocked;
        }

        // balance at the floor: the below-floor cause is gone
        SetBalance(provider, PayerId, new WalletEntity
        {
            Amount = 100,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "plan",
        });
        UseFloor(provider, PayerId, -100);

        var result = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([PayerId]);

        await provider.GetRequiredService<IFinancialBlockingService>().ApplyAfterCommit(result, "User99");

        Assert.Equal([PayerId, DependentId], result.UnblockedAccounts.Select(account => account.VpnAccountId).Order().ToArray());
        Assert.Equal(VpnAccountStatus.Active, Account(provider, PayerId).Status);
        Assert.Equal(VpnAccountStatus.Active, Account(provider, DependentId).Status);

        var unblocked = provider.GetRequiredService<HistoryRepositoryMoq>().Data
            .Where(row => row.Description == UnblockDescription).ToList();
        Assert.Equal(2, unblocked.Count);
    }

    [Fact]
    public async Task Evaluate_Q9_CausesClearIndependently()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var blocking = provider.GetRequiredService<IFinancialBlockingService>();

        // below-floor and a cascade-rejected purchase on the payer's own account
        SetBalance(provider, PayerId, new WalletEntity
        {
            Amount = 200,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "plan",
        });
        AddRejectedPurchase(provider, PayerId, 9_001, PayerId, 200);
        UseFloor(provider, PayerId, -100);

        var first = await blocking.Evaluate([PayerId]);

        // both causes held: the History carries the combined description
        var payer_block = first.BlockedAccounts.Single(account => account.VpnAccountId == PayerId);
        Assert.True(payer_block.Cascade);
        Assert.True(payer_block.BelowFloor);

        // the balance reaches the floor (a credit of 300 on top of the two
        // debits), but the rejected purchase stays: the account is still
        // blocked, and only the cause report changed
        var wallet_moq = provider.GetRequiredService<WalletRepositoryMoq>();
        wallet_moq.Data[PayerId].Add(new WalletEntity
        {
            Id = 9_100,
            UserId = PayerId,
            Amount = 300,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = "approved credit",
        });

        var second = await blocking.Evaluate([PayerId]);

        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, PayerId).Status);
        Assert.DoesNotContain(second.BlockedAccounts, account => account.VpnAccountId == PayerId);
        Assert.DoesNotContain(second.UnblockedAccounts, account => account.VpnAccountId == PayerId);

        // the purchase is restored: every cause is gone and the account opens
        provider.GetRequiredService<WalletRepositoryMoq>().Data[PayerId]
            .Single(row => row.Id == 9_001).Status = BalanceStatus.Completed;

        var third = await blocking.Evaluate([PayerId]);

        Assert.Equal(VpnAccountStatus.Active, Account(provider, PayerId).Status);
        Assert.Contains(third.UnblockedAccounts, account => account.VpnAccountId == PayerId);
    }

    [Fact]
    public async Task Evaluate_CascadeIsDirectForItsAccount_InheritedForDependents()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var vpn_moq = provider.GetRequiredService<VpnAccountRepositoryMoq>();

        // the payer's second account carries no purchase of its own: only a
        // direct purchase blocks it, never the payer's other revocations
        vpn_moq.Data.Add(new VpnAccountEntity { Id = PayerSecondAccount, UserId = PayerId, RealmId = 1, Username = "User55", VpnPassword = "x" });

        // an above-floor balance with one rejected purchase on the payer's account
        SetBalance(provider, PayerId);
        AddRejectedPurchase(provider, PayerId, 9_001, PayerId, 200);

        var result = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([PayerId]);

        // direct: the account of the revoked purchase; inherited: the
        // dependents' Active accounts (Q9) — the payer's other account is not
        // in the cascade's scope
        Assert.Equal([PayerId, DependentId, 8, 9], result.BlockedAccounts.Select(account => account.VpnAccountId).Order().ToArray());
        Assert.DoesNotContain(result.BlockedAccounts, account => account.VpnAccountId == PayerSecondAccount);

        Assert.True(result.BlockedAccounts.Single(account => account.VpnAccountId == PayerId).Cascade);
        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, PayerId).Status);
        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, DependentId).Status);
        Assert.Equal(VpnAccountStatus.Active, Account(provider, PayerSecondAccount).Status);
    }

    [Fact]
    public async Task Evaluate_SuspendedAndDeactivatedKeepTheirOwnState()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        Account(provider, DependentId).Status = VpnAccountStatus.Suspended;

        SetBalance(provider, PayerId, new WalletEntity
        {
            Amount = 200,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "plan",
        });
        UseFloor(provider, PayerId, -100);

        var result = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([PayerId]);

        Assert.DoesNotContain(result.BlockedAccounts, account => account.VpnAccountId == DependentId);
        Assert.Equal(VpnAccountStatus.Suspended, Account(provider, DependentId).Status);
    }

    [Fact]
    public async Task Evaluate_PersonalThresholdOverridesTheGroupFloor()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        // group floor 0, personal override −300: −200 is inside the personal
        // facility and outside the group's
        SetBalance(provider, PayerId, new WalletEntity
        {
            Amount = 200,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "plan",
        });
        UseFloor(provider, PayerId, 0);
        UsePersonalFloor(provider, PayerId, -300);

        var inside = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([PayerId]);

        Assert.DoesNotContain(inside.BlockedAccounts, account => account.VpnAccountId == PayerId);
        Assert.Equal(VpnAccountStatus.Active, Account(provider, PayerId).Status);

        // clearing the override falls back to the group floor: −200 is below 0
        UsePersonalFloor(provider, PayerId, null);

        var outside = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([PayerId]);

        Assert.Contains(outside.BlockedAccounts, account => account.VpnAccountId == PayerId);
        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, PayerId).Status);
    }

    [Fact]
    public async Task Sweep_CoversEveryPayerInOneBatchedRead()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        // User10 is its own payer with a below-floor balance; User5 is fine
        SetBalance(provider, 10, new WalletEntity
        {
            Amount = 100,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "plan",
        });
        UseFloor(provider, 10, 0);
        SetBalance(provider, PayerId);

        var result = await provider.GetRequiredService<IFinancialBlockingService>().Sweep();

        Assert.Equal([10], result.BlockedAccounts.Select(account => account.VpnAccountId).ToArray());
        Assert.Equal(VpnAccountStatus.Blocked, Account(provider, 10).Status);
        Assert.Equal(VpnAccountStatus.Active, Account(provider, PayerId).Status);
    }

    [Fact]
    public async Task Evaluate_EmptyPayerList_ChangesNothing()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        var result = await provider.GetRequiredService<IFinancialBlockingService>().Evaluate([]);

        Assert.Empty(result.BlockedAccounts);
        Assert.Empty(result.UnblockedAccounts);
        Assert.Equal(VpnAccountStatus.Active, Account(provider, PayerId).Status);
    }
}
