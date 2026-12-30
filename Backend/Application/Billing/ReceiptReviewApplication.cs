using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Application.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.OutSource.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Billing;

/// <summary>
/// Admin review of card-to-card receipts (Docs/15 review phase, amended
/// Docs/51 §3/§4 and Docs/52 §3/§4.3): the receipt queue with its image,
/// approve — the credit becomes counted, rejected purchases are restored and
/// the financial causes are re-evaluated — and reject — the evidence is
/// refused with no money effect. Admin only, in depth.
/// </summary>
public interface IReceiptReviewApplication
{
    Task<ApiResult<PagedResult<ReceiptRowModel>>> GetReceipts(ReceiptSearchFilter filter, int page);

    /// <summary>The stored receipt image with its sniffed content type.</summary>
    Task<(byte[] Bytes, string ContentType)> GetReceiptImage(int code);

    Task<ApiResult> Approve(int code);

    Task<ApiResult> Reject(int code);
}

class ReceiptReviewApplication(
    IInvoiceRepository invoice_repo,
    IWalletRepository wallet_repo,
    Lazy<IPanelUserRepository> panel_user_repo,
    IDebtCascadeService debt_cascade,
    IFinancialBlockingService financial_blocking,
    Lazy<IHistoryRepository> history_repo,
    Lazy<ISocialMediaService> social_srv,
    Lazy<IEmailService> email_srv,
    Lazy<ISelfServiceGuard> self_service_guard,
    IAccountSettlementGate settlement_gate,
    Lazy<IJobContext> job_context) : IReceiptReviewApplication
{
    private const int PageSize = 20;

    private const string FinanceHistoryTitle = "مالی";

    private const string ApproveHistoryDescription = "رسید تایید شد.";

    private const string RejectHistoryDescription = "رسید رد شد.";

    private IInvoiceRepository InvoiceRepo { get; } = invoice_repo;

    private IWalletRepository WalletRepo { get; } = wallet_repo;

    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;

    private IDebtCascadeService DebtCascade { get; } = debt_cascade;

    private IFinancialBlockingService FinancialBlocking { get; } = financial_blocking;

    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;

    private Lazy<ISocialMediaService> SocialSrv { get; } = social_srv;

    private Lazy<IEmailService> EmailSrv { get; } = email_srv;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    private IAccountSettlementGate SettlementGate { get; } = settlement_gate;

    private Lazy<IJobContext> JobContext { get; } = job_context;

    public async Task<ApiResult<PagedResult<ReceiptRowModel>>> GetReceipts(ReceiptSearchFilter filter, int page)
    {
        if (page < 1)
        {
            throw new UserException("شماره صفحه نامعتبر است!", $"Invalid receipts page: {page}");
        }

        await EnsureAdmin();

        var (rows, total) = await InvoiceRepo.Search(filter, page, PageSize);

        // the payer's counted balance next to every receipt — one grouped
        // read, never per-row
        var balances = await WalletRepo.GetBalances(rows.Select(row => row.UserId));

        foreach (var row in rows)
        {
            row.Balance = balances.GetValueOrDefault(row.UserId);
            row.ReceiptAtTitle = row.ReceiptAt?.ToPersianString();
        }

        return ApiResult<PagedResult<ReceiptRowModel>>.Success(new PagedResult<ReceiptRowModel>
        {
            Page = page,
            PageSize = PageSize,
            TotalCount = total,
            Items = [.. rows],
        });
    }

    public async Task<(byte[] Bytes, string ContentType)> GetReceiptImage(int code)
    {
        await EnsureAdmin();

        var bytes = await InvoiceRepo.GetReceiptImage(code)
                    ?? throw new UserException("تصویری برای این رسید ثبت نشده است!", $"Receipt image not found: code={code}");

        return (bytes, ReceiptImage.Sniff(bytes));
    }

    public async Task<ApiResult> Approve(int code)
    {
        await EnsureAdmin();

        var invoice = await GetVerifyingReceipt(code);

        return await SettlementGate.RunExclusively(invoice.UserId, () => ApproveCore(invoice));
    }

    public async Task<ApiResult> Reject(int code)
    {
        await EnsureAdmin();

        var invoice = await GetVerifyingReceipt(code);

        return await SettlementGate.RunExclusively(invoice.UserId, () => RejectCore(invoice));
    }

    private async Task<ApiResult> ApproveCore(InvoiceEntity invoice)
    {
        FinancialBlockingResult blocking;

        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            await TransitionReviewed(invoice.Code, InvoiceStatus.Completed);

            await WalletRepo.SetInvoiceRowsStatus(invoice.Code, BalanceDirection.Credit, BalanceStatus.Verifying, BalanceStatus.Completed);

            // real money arrived: rejected purchases come back oldest-first
            // and the financial causes are recomputed in the same transaction
            await DebtCascade.RestoreForCredit(invoice.UserId);

            blocking = await FinancialBlocking.Evaluate([invoice.UserId]);

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        await FinancialBlocking.ApplyAfterCommit(blocking, JobContext.Value.Username);

        // D13: the approval is a History row only — no email, no social message
        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = invoice.UserId,
            Category = EventCategory.Transaction,
            Type = EventType.Information,
            Title = FinanceHistoryTitle,
            Description = ApproveHistoryDescription,
            Price = invoice.Payable,
        });

        return ApiResult.Success("رسید تایید شد.");
    }

    private async Task<ApiResult> RejectCore(InvoiceEntity invoice)
    {
        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            await TransitionReviewed(invoice.Code, InvoiceStatus.Failed);

            await WalletRepo.SetInvoiceRowsStatus(invoice.Code, BalanceDirection.Credit, BalanceStatus.Verifying, BalanceStatus.Failed);

            // rejecting unreviewed evidence moves no counted money (Docs/51
            // §3): no credit was recorded, so there is no cascade to run and
            // no financial cause changes

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = invoice.UserId,
            Category = EventCategory.Transaction,
            Type = EventType.Warning,
            Title = FinanceHistoryTitle,
            Description = RejectHistoryDescription,
            Price = -invoice.Payable,
        });

        await NotifyRejection(invoice, []);

        return ApiResult.Success(RejectionMessage());
    }

    private async Task EnsureAdmin()
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("بررسی رسیدها فقط برای ادمین مجاز است!",
                $"Receipt review is admin-only (Docs/15 review phase): actor={actor.Username}, type={actor.Type}", 403);
        }
    }

    private async Task<InvoiceEntity> GetVerifyingReceipt(int code)
    {
        var invoice = await InvoiceRepo.GetByCode(code)
                      ?? throw new UserException("فاکتور مورد نظر پیدا نشد!", $"Invoice not found: code={code}");

        if (invoice.ReceiptAt == null)
        {
            throw new UserException("برای این فاکتور رسیدی ثبت نشده است!", $"Invoice carries no receipt: code={code}");
        }

        if (invoice.Status != InvoiceStatus.Verifying)
        {
            throw new UserException("این رسید قبلاً بررسی شده است!",
                $"Receipt already reviewed: code={code}, status={invoice.Status}");
        }

        return invoice;
    }

    private async Task TransitionReviewed(int code, InvoiceStatus to)
    {
        var updated = await InvoiceRepo.TransitionStatus(code, InvoiceStatus.Verifying, to);

        if (updated < 1)
        {
            throw new UserException("این رسید قبلاً بررسی شده است!", $"Receipt review status race lost: code={code}");
        }
    }

    /// <summary>
    /// Social-first (Docs/21 D5) with a delivery fallback: the channel the
    /// account can be reached on, else the validated email; never fails the
    /// committed rejection.
    /// </summary>
    private async Task NotifyRejection(InvoiceEntity invoice, List<BlockedAccount> blocked_accounts)
    {
        try
        {
            var payer = await PanelUserRepo.Value.GetActiveUser(invoice.UserId)
                        ?? throw new Exception($"Payer not found or inactive: id={invoice.UserId}");

            var notice = new ReceiptRejectedNotice
            {
                Amount = invoice.Payable,
                InvoiceCode = invoice.Code,
                Balance = await WalletRepo.GetBalance(invoice.UserId),
                BlockedUsernames = [.. blocked_accounts.Select(account => account.Username)],
            };

            if (SocialSrv.Value.Supports(payer))
            {
                try
                {
                    await SocialSrv.Value.ReceiptRejected(payer, notice);
                    return;
                }
                catch (Exception social_error)
                {
                    if (payer.EmailAddress == null) throw;

                    Log.Warning(social_error, "Social receipt-rejected notice failed, falling back to email: payer-id={0}", payer.Id);
                }
            }

            if (payer.EmailAddress == null)
            {
                Log.Warning("No reachable channel for the receipt-rejected notice: payer-id={0}, code={1}", payer.Id, invoice.Code);
                return;
            }

            await EmailSrv.Value.SendReceiptRejected(payer.Fullname, payer.EmailAddress, notice);
        }
        catch (Exception error)
        {
            Log.Error(error, "Sending the receipt-rejected notice failed: payer-id={0}, code={1}", invoice.UserId, invoice.Code);
        }
    }

    private static string RejectionMessage()
    {
        return "رسید رد شد.";
    }
}
