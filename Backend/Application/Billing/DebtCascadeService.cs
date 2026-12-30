using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;

namespace PhotonBypass.Application.Billing;

/// <summary>
/// The purchase-revocation half of the debt cascade (Docs/15 review phase,
/// amended Docs/51 §4 / Docs/52 §6): which Completed purchases of a payer
/// flip to <see cref="BalanceStatus.Rejected"/> — still counted — to back a
/// shortfall, and which rejected ones return to Completed as approved credit
/// arrives. Runs inside the caller's open transaction (the scoped DbContext
/// attaches the steps). The account statuses those purchases imply are owned
/// by <see cref="IFinancialBlockingService"/>.
/// </summary>
public interface IDebtCascadeService
{
    /// <summary>
    /// Revokes the newest Completed purchases of the payer — debit row
    /// <see cref="BalanceStatus.Rejected"/>, still counted (D1) — until their
    /// sum covers the shortfall of the counted balance below the effective
    /// floor (D2). Renewal rows are never touched; the crossing purchase is
    /// revoked in full.
    /// </summary>
    Task<DebtCascadeResult> BlockForDebt(int user_id);

    /// <summary>
    /// Restores rejected purchases oldest-first: the newest ones whose sum
    /// still covers the shortfall stay rejected (D2) while the balance and
    /// the floor allow the rest to return.
    /// </summary>
    Task<DebtCascadeResult> RestoreForCredit(int user_id);
}

class DebtCascadeService(
    IWalletRepository wallet_repo,
    IRenewalRepository renewal_repo,
    IGroupThreshold group_threshold) : IDebtCascadeService
{
    private IWalletRepository WalletRepo { get; } = wallet_repo;

    private IRenewalRepository RenewalRepo { get; } = renewal_repo;

    private IGroupThreshold GroupThreshold { get; } = group_threshold;

    public async Task<DebtCascadeResult> BlockForDebt(int user_id)
    {
        var result = new DebtCascadeResult();

        // a Verifying receipt never counted (Docs/52 §0), so the counted
        // balance is the floor here: rejecting unreviewed evidence cannot
        // create a shortfall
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

        return result;
    }

    public async Task<DebtCascadeResult> RestoreForCredit(int user_id)
    {
        var result = new DebtCascadeResult();

        var rejected = await RenewalRepo.GetPurchasesByDebitStatus(user_id, BalanceStatus.Rejected);

        if (rejected.Count == 0) return result;

        // restoring keeps every debit counted, so the balance — and with it
        // the selection — is stable: compute the kept prefix once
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

        return result;
    }

    /// <summary>
    /// A = max(0, T − counted balance) of the payer (Docs/15 note 2, amended
    /// Docs/52 §0). T is the effective floor of the payer whatever their
    /// panel status: reading it through the active-user lookup made a
    /// deactivated debtor over-rejected.
    /// </summary>
    private async Task<int> Shortfall(int user_id)
    {
        var floor = await GroupThreshold.PurchaseFloor(user_id);

        return Math.Max(0, floor - await WalletRepo.GetBalance(user_id));
    }
}
