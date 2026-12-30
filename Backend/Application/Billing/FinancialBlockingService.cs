using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using Serilog;

namespace PhotonBypass.Application.Billing;

/// <summary>
/// The single evaluator of financial blocking (Docs/51 §4, Docs/52 §6, Q9):
/// the union of the below-floor, direct-cascade and inherited-cascade causes
/// per account, resolved by payer, and the <see cref="VpnAccountStatus.Blocked"/>
/// transitions it implies. The money events (receipt approval, rejection of an
/// approved credit, a delivered purchase) call <see cref="Evaluate"/>; the
/// periodic sweep calls <see cref="Sweep"/>. Radius sync and the History rows
/// run after the commit through <see cref="ApplyAfterCommit"/>.
/// </summary>
public interface IFinancialBlockingService
{
    /// <summary>
    /// Recomputes the causes of every account in the given payers' scope —
    /// the payer's own accounts and the accounts of dependents who cannot
    /// renew — and applies the status transitions. Enlists in the caller's
    /// open transaction when there is one.
    /// </summary>
    Task<FinancialBlockingResult> Evaluate(IReadOnlyCollection<int> payer_ids);

    /// <summary>
    /// The periodic sweep (Docs/51 §4): every payer in one batched read of
    /// balances, effective floors and outstanding rejections; the same cause
    /// union and transitions as <see cref="Evaluate"/>. Changing a threshold
    /// never triggers an immediate run — this sweep applies it.
    /// </summary>
    Task<FinancialBlockingResult> Sweep();

    /// <summary>
    /// Best-effort radius sync (with retries) and the per-account History rows
    /// of a committed result; every step is isolated and never surfaces as a
    /// failed money event.
    /// </summary>
    Task ApplyAfterCommit(FinancialBlockingResult result, string issuer_username);
}

class FinancialBlockingService(
    IWalletRepository wallet_repo,
    IVpnAccountRepository vpn_account_repo,
    Lazy<IAccountRadiusSyncService> account_radius_srv,
    Lazy<IHistoryRepository> history_repo,
    TimeProvider time_provider) : IFinancialBlockingService
{
    private const string BlockedHistoryTitle = "مسدود";

    private const string BelowFloorBlockDescription = "اکانت به علت موجودی زیر آستانه مسدود شد.";

    private const string CascadeBlockDescription = "اکانت به علت بدهی کیف پول مسدود شد.";

    private const string CombinedBlockDescription = "اکانت به علت بدهی و موجودی زیر آستانه مسدود شد.";

    private const string UnblockDescription = "علت مالی مسدودی برطرف شد؛ اکانت فعال شد.";

    private const int MaxRadiusAttempts = 3;

    private static readonly TimeSpan RadiusRetryDelay = TimeSpan.FromSeconds(2);

    private IWalletRepository WalletRepo { get; } = wallet_repo;

    private IVpnAccountRepository VpnAccountRepo { get; } = vpn_account_repo;

    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;

    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;

    private TimeProvider TimeProvider { get; } = time_provider;

    public async Task<FinancialBlockingResult> Evaluate(IReadOnlyCollection<int> payer_ids)
    {
        if (payer_ids.Count == 0)
        {
            return new FinancialBlockingResult();
        }

        return await Apply(await WalletRepo.GetFinancialBlockingScope(payer_ids));
    }

    public async Task<FinancialBlockingResult> Sweep()
    {
        return await Apply(await WalletRepo.GetFinancialBlockingScope(null));
    }

    /// <summary>
    /// The transitions the rows imply: Blocked replaces only Active, and an
    /// account leaves Blocked only after every applicable cause cleared
    /// (Q9 — the causes clear independently). Suspended and Deactivated
    /// accounts keep their own state.
    /// </summary>
    private async Task<FinancialBlockingResult> Apply(List<FinancialBlockingRow> rows)
    {
        var result = new FinancialBlockingResult();

        var to_block = rows.Where(row => row.AccountStatus == VpnAccountStatus.Active && row.Blocked).ToList();

        if (to_block.Count > 0)
        {
            await VpnAccountRepo.SetStatusFrom(
                to_block.Select(row => row.VpnAccountId), VpnAccountStatus.Active, VpnAccountStatus.Blocked);

            result.BlockedAccounts.AddRange(to_block.Select(ToChange));
        }

        var to_unblock = rows.Where(row => row.AccountStatus == VpnAccountStatus.Blocked && !row.Blocked).ToList();

        if (to_unblock.Count > 0)
        {
            await VpnAccountRepo.SetStatusFrom(
                to_unblock.Select(row => row.VpnAccountId), VpnAccountStatus.Blocked, VpnAccountStatus.Active);

            result.UnblockedAccounts.AddRange(to_unblock.Select(ToChange));
        }

        return result;
    }

    public async Task ApplyAfterCommit(FinancialBlockingResult result, string issuer_username)
    {
        if (result.BlockedAccounts.Count > 0)
        {
            await RadiusBestEffort(result.BlockedAccounts, deactivate: true);

            foreach (var account in result.BlockedAccounts)
            {
                await BestEffort(
                    () => HistoryRepo.Value.Save(issuer_username, BlockHistory(account, EventType.Warning, BlockDescription(account))),
                    $"Saving the blocked-account history failed (account={account.Username})");
            }
        }

        if (result.UnblockedAccounts.Count > 0)
        {
            await RadiusBestEffort(result.UnblockedAccounts, deactivate: false);

            foreach (var account in result.UnblockedAccounts)
            {
                await BestEffort(
                    () => HistoryRepo.Value.Save(issuer_username, BlockHistory(account, EventType.Information, UnblockDescription)),
                    $"Saving the unblocked-account history failed (account={account.Username})");
            }
        }
    }

    private static BlockedAccount ToChange(FinancialBlockingRow row)
    {
        return new BlockedAccount(row.VpnAccountId, row.Username, row.OwnerUserId, row.BelowFloor, row.DirectCascade || row.InheritedCascade);
    }

    private static string BlockDescription(BlockedAccount account)
    {
        return (account.BelowFloor, account.Cascade) switch
        {
            (true, true) => CombinedBlockDescription,
            (true, false) => BelowFloorBlockDescription,
            _ => CascadeBlockDescription,
        };
    }

    private static HistoryEntity BlockHistory(BlockedAccount account, EventType type, string description)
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
    /// The radius sync retries like the old threshold rule did: three
    /// attempts with a delay, then the hourly sweep reconciles. A failed sync
    /// never surfaces to the caller.
    /// </summary>
    private async Task RadiusBestEffort(List<BlockedAccount> accounts, bool deactivate)
    {
        var usernames = accounts.Select(account => account.Username).ToList();
        var targets = string.Join(",", usernames);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (deactivate)
                {
                    await AccountRadiusSrv.Value.DeactivateUsers(usernames);
                }
                else
                {
                    await AccountRadiusSrv.Value.ActivateUsers(usernames);
                }

                return;
            }
            catch (Exception error)
            {
                if (attempt >= MaxRadiusAttempts)
                {
                    Log.Error(error, "[financial-blocking] Radius sync failed after {Attempts} attempts; the hourly sweep retries: deactivate={Deactivate}, targets={Targets}",
                        attempt, deactivate, targets);

                    return;
                }

                Log.Warning(error, "[financial-blocking] Radius sync failed, retrying: deactivate={Deactivate}, attempt={Attempt}/{MaxAttempts}",
                    deactivate, attempt, MaxRadiusAttempts);
            }

            await Task.Delay(RadiusRetryDelay, TimeProvider);
        }
    }

    private static async Task BestEffort(Func<Task> step, string failure)
    {
        try
        {
            await step();
        }
        catch (Exception error)
        {
            Log.Error(error, "[financial-blocking] {0}", failure);
        }
    }
}
