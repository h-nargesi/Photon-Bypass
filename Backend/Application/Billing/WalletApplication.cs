using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Billing;

/// <summary>
/// Admin wallet operations (Docs/20 phase 3, D5): transparent manual
/// adjustments (append-only ledger row with the acting admin) and the
/// per-account wallet history with server-side paging.
/// </summary>
public interface IWalletApplication
{
    /// <summary>
    /// Records a manual Completed credit/debit on the target's wallet with the
    /// acting admin as <c>ActorId</c>. Negative balances are allowed (D5);
    /// a credit restores the target's rejected purchases oldest-first
    /// (Docs/15 review phase, D6) and the deactivation threshold rule runs
    /// afterwards.
    /// </summary>
    Task<ApiResult> Adjust(BalanceDirection direction, int amount, string? description);

    /// <summary>
    /// Wallet history of the request target: the account owner itself (with
    /// AllowSelfService) or the admin — a manager never sees a subordinate's
    /// wallet (Docs/20 §3).
    /// </summary>
    Task<ApiResult<PagedResult<WalletTransactionModel>>> GetHistory(int page);
}

class WalletApplication(
    IWalletRepository wallet_repo,
    Lazy<IPanelUserRepository> panel_user_repo,
    Lazy<IAccountApplication> account_app,
    Lazy<IHistoryRepository> history_repo,
    Lazy<IWalletThresholdService> wallet_threshold_srv,
    Lazy<IDebtCascadeService> debt_cascade,
    IAccountSettlementGate settlement_gate,
    Lazy<ISelfServiceGuard> self_service_guard,
    Lazy<IJobContext> job_context) : IWalletApplication
{
    private const int HistoryPageSize = 20;

    private const int DescriptionMaxLength = 127;

    private const string FinanceHistoryTitle = "مالی";

    private const string AdjustHistoryDescription = "تراکنش دستی کیف پول توسط ادمین ثبت شد.";

    private IWalletRepository WalletRepo { get; } = wallet_repo;

    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;

    private Lazy<IAccountApplication> AccountApp { get; } = account_app;

    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;

    private Lazy<IWalletThresholdService> WalletThresholdSrv { get; } = wallet_threshold_srv;

    private Lazy<IDebtCascadeService> DebtCascade { get; } = debt_cascade;

    private IAccountSettlementGate SettlementGate { get; } = settlement_gate;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    private Lazy<IJobContext> JobContext { get; } = job_context;

    public async Task<ApiResult> Adjust(BalanceDirection direction, int amount, string? description)
    {
        if (!Enum.IsDefined(direction))
        {
            throw new UserException("نوع تراکنش نامعتبر است!", $"Invalid adjust direction: {direction}");
        }

        if (amount < 1)
        {
            throw new UserException("مبلغ وارد شده معتبر نیست!", $"Invalid adjust amount: {amount}");
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            throw new UserException("توضیح تراکنش الزامی است!", "Manual wallet adjustments require a description (Docs/20 D5).");
        }

        description = description.Trim();

        if (description.Length > DescriptionMaxLength)
        {
            throw new UserException("توضیح تراکنش بیش از حد طولانی است!",
                $"Adjust description too long: {description.Length} > {DescriptionMaxLength}");
        }

        // ResolvePayingActor keeps the D6 rule symmetric: adjusting one's own
        // wallet is a self financial operation, acting on another account is not.
        var actor = await SelfServiceGuard.Value.ResolvePayingActor();
        var target = await AccountApp.Value.GetActiveUser(JobContext.Value.Target);

        // serialized with the receipt review of the same payer: both pick the
        // purchases to restore from the strict balance
        await SettlementGate.RunExclusively(target.Id, async () =>
        {
            var cascade = await SaveAdjustment(target.Id, actor.Id, direction, amount, description);

            if (cascade != null)
            {
                await DebtCascade.Value.ApplyAfterCommit(cascade, JobContext.Value.Username);
            }

            // A debit can push the account below the deactivation threshold (D5:
            // negative balance is allowed — the threshold rule is the antidote).
            await WalletThresholdSrv.Value.Evaluate(target.Id);
        });

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = target.Id,
            Category = EventCategory.Transaction,
            Type = EventType.Information,
            Title = FinanceHistoryTitle,
            Description = AdjustHistoryDescription,
            Price = amount * (int)direction,
        });

        Log.Information("Manual wallet adjustment: actor-id={0}, target-id={1}, direction={2}, amount={3}",
            actor.Id, target.Id, direction, amount);

        return ApiResult.Success("تراکنش کیف پول ثبت شد.");
    }

    /// <summary>The credit/debit row and — for a credit — the restore step, in one transaction.</summary>
    private async Task<DebtCascadeResult?> SaveAdjustment(int target_id, int actor_id, BalanceDirection direction, int amount, string description)
    {
        DebtCascadeResult? cascade = null;

        await WalletRepo.DbContext.BeginTransactionAsync();

        try
        {
            await WalletRepo.Save(new WalletEntity
            {
                UserId = target_id,
                Amount = amount,
                Direction = direction,
                Status = BalanceStatus.Completed,
                Description = description,
                ActorId = actor_id,
            });

            // D6: an admin credit is real money — rejected purchases come
            // back oldest-first in the same transaction as the credit row
            if (direction == BalanceDirection.Credit)
            {
                cascade = await DebtCascade.Value.RestoreForCredit(target_id);
            }

            await WalletRepo.DbContext.CommitAsync();
        }
        catch
        {
            await WalletRepo.DbContext.RollbackAsync();
            throw;
        }

        return cascade;
    }

    public async Task<ApiResult<PagedResult<WalletTransactionModel>>> GetHistory(int page)
    {
        if (page < 1)
        {
            throw new UserException("شماره صفحه نامعتبر است!", $"Invalid wallet history page: {page}");
        }

        await EnsureHistoryAccess();

        var target = await AccountApp.Value.GetActiveUser(JobContext.Value.Target);

        var (rows, total) = await WalletRepo.GetHistory(target.Id, page, HistoryPageSize);

        var actors = await PanelUserRepo.Value.GetUsernamesByUserId(
            rows.Where(r => r.ActorId.HasValue).Select(r => r.ActorId!.Value));

        var items = rows.Select(row => new WalletTransactionModel
        {
            Id = row.Id,
            Amount = row.Amount,
            Direction = row.Direction,
            Status = row.Status,
            Description = row.Description,
            InvoiceCode = row.InvoiceCode,
            Actor = row.ActorId.HasValue && actors.TryGetValue(row.ActorId.Value, out var actor) ? actor : null,
            EventTime = row.Created,
            EventTimeTitle = row.Created.ToPersianString(),
        });

        return ApiResult<PagedResult<WalletTransactionModel>>.Success(new PagedResult<WalletTransactionModel>
        {
            Page = page,
            PageSize = HistoryPageSize,
            TotalCount = total,
            Items = [.. items],
        });
    }

    private async Task EnsureHistoryAccess()
    {
        var context = JobContext.Value;

        if (context.Target == context.Username)
        {
            // own wallet: the customer gate applies (D6, Docs/40 D5)
            await SelfServiceGuard.Value.EnsureCanRenew();
            return;
        }

        // On-behalf view: only the admin may read another account's wallet —
        // even a manager is refused a subordinate's wallet (Docs/20 §3).
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("مشاهده کیف پول کاربر دیگر مجاز نیست!",
                $"Wallet history of another account is admin-only (Docs/20 phase 3): actor={actor.Username}, target={context.Target}",
                403);
        }
    }
}
