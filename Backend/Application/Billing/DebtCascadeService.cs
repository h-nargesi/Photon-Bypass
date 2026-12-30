using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using Serilog;

namespace PhotonBypass.Application.Billing;

/// <summary>
/// Two-phase debt cascade of the receipt review (Docs/15 review phase): the
/// repository steps of <see cref="BlockForDebt"/> / <see cref="RestoreForCredit"/>
/// run inside the caller's open transaction (the scoped DbContext attaches
/// them), the radius sync and the History rows run after the commit through
/// <see cref="ApplyAfterCommit"/>.
/// </summary>
public interface IDebtCascadeService
{
    /// <summary>
    /// Revokes the newest Completed purchases of the payer — debit row
    /// <see cref="BalanceStatus.Rejected"/>, still counted (D1) — until their
    /// sum covers the shortfall of the strict balance below the threshold (D2),
    /// and blocks their Active accounts. Renewal rows are never touched.
    /// </summary>
    Task<DebtCascadeResult> BlockForDebt(int user_id);

    /// <summary>
    /// Restores rejected purchases oldest-first: the newest ones whose sum
    /// still covers the shortfall stay rejected (D2); an account leaves
    /// Blocked once none of its purchases is rejected anymore (D5).
    /// </summary>
    Task<DebtCascadeResult> RestoreForCredit(int user_id);

    /// <summary>Best-effort radius sync and History rows of a committed result; every step is isolated.</summary>
    Task ApplyAfterCommit(DebtCascadeResult result, string issuer_username);
}

class DebtCascadeService(
    IWalletRepository wallet_repo,
    IRenewalRepository renewal_repo,
    IVpnAccountRepository vpn_account_repo,
    Lazy<IAccountRadiusSyncService> account_radius_srv,
    Lazy<IHistoryRepository> history_repo,
    IGroupThreshold group_threshold) : IDebtCascadeService
{
    private const string BlockedHistoryTitle = "مسدود";

    private const string BlockedHistoryDescription = "اکانت به علت بدهی کیف پول مسدود شد.";

    private const string UnblockedHistoryDescription = "بدهی تسویه شد؛ اکانت فعال شد.";

    private IWalletRepository WalletRepo { get; } = wallet_repo;

    private IRenewalRepository RenewalRepo { get; } = renewal_repo;

    private IVpnAccountRepository VpnAccountRepo { get; } = vpn_account_repo;

    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;

    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;

    private IGroupThreshold GroupThreshold { get; } = group_threshold;

    public async Task<DebtCascadeResult> BlockForDebt(int user_id)
    {
        var result = new DebtCascadeResult();

        // the strict balance is the floor here: a Verifying credit that stops
        // counting once this rejection lands must not shrink the shortfall
        var shortfall = await Shortfall(user_id);

        if (shortfall <= 0) return result;

        var candidates = await RenewalRepo.GetPurchasesByDebitStatus(user_id, BalanceStatus.Completed);

        // newest first until the sum covers the shortfall — the crossing
        // purchase is revoked whole (D2); exhausted candidates leave the rest
        // of the shortfall to the threshold rule
        var selection = new List<PurchaseDebitRow>();
        var covered = 0;

        foreach (var purchase in candidates)
        {
            selection.Add(purchase);
            covered += purchase.Amount;

            if (covered >= shortfall) break;
        }

        if (selection.Count == 0) return result;

        await WalletRepo.SetRowsStatus(selection.Select(purchase => purchase.DebitId), BalanceStatus.Completed, BalanceStatus.Rejected);

        result.RevokedPurchases.AddRange(selection);

        // Blocked replaces only Active: a suspended or deactivated account
        // keeps its own state — only the purchase is revoked (D4)
        var to_block = selection.Where(purchase => purchase.AccountStatus == VpnAccountStatus.Active)
            .DistinctBy(purchase => purchase.VpnAccountId)
            .ToList();

        await MoveAccounts(to_block, VpnAccountStatus.Active, VpnAccountStatus.Blocked);

        result.BlockedAccounts.AddRange(to_block.Select(purchase => ToChange(purchase)));

        return result;
    }

    public async Task<DebtCascadeResult> RestoreForCredit(int user_id)
    {
        var result = new DebtCascadeResult();

        var rejected = await RenewalRepo.GetPurchasesByDebitStatus(user_id, BalanceStatus.Rejected);

        if (rejected.Count == 0) return result;

        // restoring keeps every debit counted, so the strict balance — and with
        // it the selection — is stable: compute the kept prefix once
        var shortfall = await Shortfall(user_id);

        var kept = 0;
        var kept_amount = 0;

        while (kept < rejected.Count && kept_amount < shortfall)
        {
            kept_amount += rejected[kept].Amount;
            kept++;
        }

        var restore = rejected.Skip(kept).ToList();

        if (restore.Count == 0) return result;

        await WalletRepo.SetRowsStatus(restore.Select(purchase => purchase.DebitId), BalanceStatus.Rejected, BalanceStatus.Completed);

        result.RestoredPurchases.AddRange(restore);

        // an account leaves Blocked only when none of its purchases — any
        // payer's — is rejected anymore; a Pending invoice never blocks it (D5)
        var blocked_candidates = restore.Where(purchase => purchase.AccountStatus == VpnAccountStatus.Blocked)
            .DistinctBy(purchase => purchase.VpnAccountId)
            .ToList();

        if (blocked_candidates.Count > 0)
        {
            var still_rejected = await RenewalRepo.GetAccountIdsWithRejectedPurchase(blocked_candidates.Select(purchase => purchase.VpnAccountId));

            var to_unblock = blocked_candidates.Where(purchase => !still_rejected.Contains(purchase.VpnAccountId)).ToList();

            await MoveAccounts(to_unblock, VpnAccountStatus.Blocked, VpnAccountStatus.Active);

            result.UnblockedAccounts.AddRange(to_unblock.Select(ToChange));
        }

        return result;
    }

    public async Task ApplyAfterCommit(DebtCascadeResult result, string issuer_username)
    {
        if (result.BlockedAccounts.Count > 0)
        {
            await BestEffort(
                () => AccountRadiusSrv.Value.DeactivateUsers(result.BlockedAccounts.Select(account => account.Username)),
                $"Deactivating blocked accounts on the servers failed (user={result.BlockedAccounts[0].OwnerUserId})");

            foreach (var account in result.BlockedAccounts)
            {
                await BestEffort(
                    () => HistoryRepo.Value.Save(issuer_username, DebtHistory(account, EventType.Warning, BlockedHistoryDescription)),
                    $"Saving the blocked-account history failed (account={account.Username})");
            }
        }

        if (result.UnblockedAccounts.Count > 0)
        {
            await BestEffort(
                () => AccountRadiusSrv.Value.ActivateUsers(result.UnblockedAccounts.Select(account => account.Username)),
                $"Re-enabling unblocked accounts on the servers failed (user={result.UnblockedAccounts[0].OwnerUserId})");

            foreach (var account in result.UnblockedAccounts)
            {
                await BestEffort(
                    () => HistoryRepo.Value.Save(issuer_username, DebtHistory(account, EventType.Information, UnblockedHistoryDescription)),
                    $"Saving the unblocked-account history failed (account={account.Username})");
            }
        }
    }

    /// <summary>
    /// A = max(0, T − counted balance) of the payer (Docs/15 note 2, amended
    /// Docs/52 §0). T is the effective floor of the payer whatever their
    /// panel status: reading it through the active-user lookup made a
    /// deactivated debtor over-rejected. A Verifying receipt never counted,
    /// so rejecting unreviewed evidence cannot move the shortfall.
    /// </summary>
    private async Task<int> Shortfall(int user_id)
    {
        var floor = await GroupThreshold.PurchaseFloor(user_id);

        return Math.Max(0, floor - await WalletRepo.GetBalance(user_id));
    }

    private async Task MoveAccounts(List<PurchaseDebitRow> purchases, VpnAccountStatus from, VpnAccountStatus to)
    {
        var account_ids = purchases.Select(purchase => purchase.VpnAccountId).Distinct().ToList();

        if (account_ids.Count == 0) return;

        await VpnAccountRepo.SetStatusFrom(account_ids, from, to);
    }

    private static AccountDebtChange ToChange(PurchaseDebitRow purchase)
    {
        return new AccountDebtChange(purchase.VpnAccountId, purchase.Username, purchase.OwnerUserId);
    }

    private static HistoryEntity DebtHistory(AccountDebtChange account, EventType type, string description)
    {
        return new HistoryEntity
        {
            Target = account.OwnerUserId,
            VpnAccountId = account.VpnAccountId,
            Category = EventCategory.Security,
            Type = type,
            Title = BlockedHistoryTitle,
            Description = description,
        };
    }

    /// <summary>
    /// Every post-commit step is isolated: the rows are committed, a failed
    /// radius sync is reconciled by the hourly sweep and a failed History row
    /// must never surface as a failed review.
    /// </summary>
    private static async Task BestEffort(Func<Task> step, string failure)
    {
        try
        {
            await step();
        }
        catch (Exception error)
        {
            Log.Error(error, "[debt-cascade] {0}", failure);
        }
    }
}
