using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Application.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;

namespace PhotonBypass.Application.Billing;

/// <summary>
/// The admin wallet-history view (Docs/20 phase 3): the target's transactions
/// paged, newest first. The money itself moves only through invoice-backed
/// postings — the bank deposit, the gift and the receipt review (Docs/51
/// §1.2–§1.5); the free debit/credit adjustment was removed with them
/// (Docs/51 §1.9, Docs/52 §8.3).
/// </summary>
public interface IWalletApplication
{
    Task<ApiResult<PagedResult<WalletTransactionModel>>> GetHistory(int page);
}

class WalletApplication(
    IWalletRepository wallet_repo,
    Lazy<IPanelUserRepository> panel_user_repo,
    Lazy<IAccountApplication> account_app,
    Lazy<ISelfServiceGuard> self_service_guard,
    Lazy<IJobContext> job_context) : IWalletApplication
{
    private const int HistoryPageSize = 20;

    private IWalletRepository WalletRepo { get; } = wallet_repo;

    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;

    private Lazy<IAccountApplication> AccountApp { get; } = account_app;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    private Lazy<IJobContext> JobContext { get; } = job_context;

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
