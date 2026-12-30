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
/// the financial causes are re-evaluated — reject — the evidence is refused
/// with a mandatory reason and zero money effect — and the rejection of a
/// previously approved credit — the credit leaves the counted balance, the
/// debt cascade and the financial causes follow. Admin only, in depth.
/// </summary>
public interface IReceiptReviewApplication
{
    Task<ApiResult<PagedResult<ReceiptRowModel>>> GetReceipts(ReceiptSearchFilter filter, int page);

    /// <summary>The stored receipt image with its sniffed content type.</summary>
    Task<(byte[] Bytes, string ContentType)> GetReceiptImage(int code);

    Task<ApiResult> Approve(int code);

    /// <summary>Rejects a receipt awaiting review: no credit was recorded, nothing is taken (Docs/51 §3).</summary>
    Task<ApiResult> Reject(int code, string reason);

    /// <summary>
    /// Rejects a previously approved credit (Docs/51 §1.5): the invoice goes
    /// Completed → Failed, the credit leaves the counted balance, and the
    /// debt cascade and the financial causes are re-evaluated. Works for an
    /// approved receipt and for a Gift invoice; an ordinary settled purchase
    /// without a credit row is refused.
    /// </summary>
    Task<ApiResult> RejectApproved(int code, string reason);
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

    private const string ApprovedRejectionDescription = "اعتبار تاییدشده رد شد.";

    /// <summary>The History column is NVARCHAR(127): the reason is capped so the row always fits.</summary>
    private const int MaxRejectionReasonLength = 100;

    private const string ReasonPrefix = "دلیل: ";

    private const string EmptyRejectionReasonError = "دلیل رد رسید الزامی است!";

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

    public async Task<ApiResult> Reject(int code, string reason)
    {
        await EnsureAdmin();

        var invoice = await GetVerifyingReceipt(code);
        var trimmed = RequireRejectionReason(reason);

        return await SettlementGate.RunExclusively(invoice.UserId, () => RejectCore(invoice, trimmed));
    }

    public async Task<ApiResult> RejectApproved(int code, string reason)
    {
        await EnsureAdmin();

        var invoice = await InvoiceRepo.GetByCode(code)
                      ?? throw new UserException("فاکتور مورد نظر پیدا نشد!", $"Invoice not found: code={code}");

        var trimmed = RequireRejectionReason(reason);

        if (invoice.Status != InvoiceStatus.Completed)
        {
            throw new UserException("این فاکتور در وضعیت قابل ردی نیست!",
                $"Only a completed invoice's credit can be rejected: code={code}, status={invoice.Status}");
        }

        // the rejection removes an approved credit: an invoice settled purely
        // from the wallet (a debit row only) carries none and is refused
        var has_credit = (await WalletRepo.GetTransactions(invoice.UserId))
            .Any(row => row.InvoiceCode == code
                && row.Direction == BalanceDirection.Credit
                && row.Status == BalanceStatus.Completed);

        if (!has_credit)
        {
            throw new UserException("این فاکتور اعتبار قابل ردی ندارد!",
                $"The invoice carries no approved credit to reject: code={code}");
        }

        return await SettlementGate.RunExclusively(invoice.UserId, () => RejectApprovedCore(invoice, trimmed));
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

    private async Task<ApiResult> RejectCore(InvoiceEntity invoice, string reason)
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

        // the mandatory reason stays in the History row (Docs/51 §6)
        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = invoice.UserId,
            Category = EventCategory.Transaction,
            Type = EventType.Warning,
            Title = FinanceHistoryTitle,
            Description = $"{RejectHistoryDescription} {ReasonPrefix}{reason}",
            Price = -invoice.Payable,
        });

        await NotifyRejection(invoice, []);

        return ApiResult.Success(RejectionMessage());
    }

    /// <summary>
    /// The credit leaves the counted balance, so the shortfall it covered
    /// opens again: the cascade revokes purchases and the financial causes
    /// are re-evaluated in the same transaction (Docs/51 §1.5/§4). The
    /// invoice CAS (Completed → Failed) and the credit-row CAS make a
    /// repeated rejection refuse without removing anything twice.
    /// </summary>
    private async Task<ApiResult> RejectApprovedCore(InvoiceEntity invoice, string reason)
    {
        FinancialBlockingResult blocking;
        DebtCascadeResult cascade;

        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            var updated = await InvoiceRepo.TransitionStatus(invoice.Code, InvoiceStatus.Completed, InvoiceStatus.Failed);

            if (updated < 1)
            {
                throw new UserException("این فاکتور قبلاً رد شده است!",
                    $"Approved-credit rejection race lost: code={invoice.Code}");
            }

            // the approved credit leaves the counted set: the status flips
            // only the completed credit rows of this invoice
            await WalletRepo.SetInvoiceRowsStatus(invoice.Code, BalanceDirection.Credit, BalanceStatus.Completed, BalanceStatus.Failed);

            cascade = await DebtCascade.BlockForDebt(invoice.UserId);

            blocking = await FinancialBlocking.Evaluate([invoice.UserId]);

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        await FinancialBlocking.ApplyAfterCommit(blocking, JobContext.Value.Username);

        // the revocation summary row, exactly like the pre-approval rejection
        // path of the old cascade (Docs/15 D4)
        var revoked = cascade.RevokedPurchases;

        if (revoked.Count > 0)
        {
            await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
            {
                Target = invoice.UserId,
                Category = EventCategory.Transaction,
                Type = EventType.Warning,
                Title = FinanceHistoryTitle,
                Description = $"{revoked.Count} خرید به علت بدهی باطل شد.",
                Price = -revoked.Sum(purchase => purchase.Amount),
            });
        }

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = invoice.UserId,
            Category = EventCategory.Transaction,
            Type = EventType.Warning,
            Title = FinanceHistoryTitle,
            Description = $"{ApprovedRejectionDescription} {ReasonPrefix}{reason}",
            Price = -invoice.Payable,
        });

        await NotifyRejection(invoice, [.. blocking.BlockedAccounts]);

        return ApiResult.Success(ApprovedRejectionMessage(revoked.Count, blocking.BlockedAccounts.Count));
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

    /// <summary>A rejection reason is mandatory and kept in History (Docs/51 §1.5/§6).</summary>
    private static string RequireRejectionReason(string reason)
    {
        var trimmed = (reason ?? string.Empty).Trim();

        if (trimmed.Length < 1)
        {
            throw new UserException(EmptyRejectionReasonError, "The rejection reason is mandatory (Docs/51 1.5).");
        }

        if (trimmed.Length > MaxRejectionReasonLength)
        {
            throw new UserException("دلیل رد بیش از حد طولانی است!",
                $"Rejection reason too long: {trimmed.Length} > {MaxRejectionReasonLength}");
        }

        return trimmed;
    }

    private static string RejectionMessage()
    {
        return "رسید رد شد.";
    }

    private static string ApprovedRejectionMessage(int revoked_purchases, int blocked_accounts)
    {
        return $"اعتبار تاییدشده رد شد. {revoked_purchases} خرید باطل شد. {blocked_accounts} اکانت مسدود شد.";
    }
}
