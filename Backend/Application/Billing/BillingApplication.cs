using Microsoft.Extensions.Options;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Billing;

class BillingApplication(
    IWalletRepository wallet_repo,
    IInvoiceRepository invoice_repo,
    Lazy<IHistoryRepository> history_repo,
    Lazy<IPlanApplication> plan_app,
    IFinancialBlockingService financial_blocking,
    IAccountSettlementGate settlement_gate,
    IOptions<ManagementOptions> options,
    Lazy<ISelfServiceGuard> self_service_guard,
    Lazy<IJobContext> job_context)
    : IBillingApplication
{
    private const string WalletDeductionItemTitle = "کسر کیف پول";

    /// <summary>The debt part embedded in a payable above the total (Docs/34 D6).</summary>
    private const string DebtSettlementItemTitle = "تسویه بدهی قبلی";

    private static readonly string[] ReceiptImageContentTypes = ["image/jpeg", "image/png", "image/webp"];

    private static readonly string[] ReceiptImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    private IWalletRepository WalletRepo { get; } = wallet_repo;
    private IInvoiceRepository InvoiceRepo { get; } = invoice_repo;
    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;
    private Lazy<IPlanApplication> PlanApp { get; } = plan_app;
    private IFinancialBlockingService FinancialBlocking { get; } = financial_blocking;
    private IAccountSettlementGate SettlementGate { get; } = settlement_gate;
    private IOptions<ManagementOptions> Options { get; } = options;
    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;
    private Lazy<IJobContext> JobContext { get; } = job_context;

    public async Task<ApiResult<int?>> IssueTopUp(int value)
    {
        // amounts are Toman (Docs/35); the 5M cap keeps an int wallet column
        // and its balance sums far from the INT ceiling for monthly traffic
        if (value is < 1 or > 5_000_000)
        {
            throw new UserException("مبلغ وارد شده معتبر نیست!", $"Invalid pay amount: {value}");
        }

        var user_id = (await SelfServiceGuard.Value.ResolvePayingActor()).Id;

        // Docs/51 D1 / Docs/52 D5: one open invoice per payer — a Verifying
        // receipt refuses the issue, otherwise every open invoice cancels
        if (await InvoiceRepo.HasVerifyingInvoice(user_id))
        {
            throw new UserException("رسید پرداخت شما در انتظار بررسی است؛ تا تعیین تکلیف آن فاکتور جدیدی صادر نمی‌شود.",
                $"A verifying receipt holds the issue: user-id={user_id}");
        }

        var code = await InvoiceRepo.GenerateNewInvoiceCode();

        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            await InvoiceRepo.CancelOpenInvoices(user_id);

            await InvoiceRepo.Insert(new InvoiceEntity
            {
                Code = code,
                UserId = user_id,
                Kind = InvoiceKind.TopUp,
                Title = "افزایش موجودی",
                TotalPrice = value,
                WalletDeduction = 0,
                Payable = value,
                Status = InvoiceStatus.Pending,
            });

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        Log.Information("Top-Up invoice issued: user-id={0}, code={1}, value={2}", user_id, code, value);

        await SaveIssueHistory(user_id, value);

        return ApiResult<int?>.Success(code);
    }

    public async Task<ApiResult<int?>> IssuePlanInvoice(int estimate, string action, string title, int? vpn_account_id = null, PlanQuote? quote = null, int? actor_id = null)
    {
        var user_id = RequireUserId();
        var balance = await WalletRepo.GetBalance(user_id);

        // Docs/51 D1 / Docs/52 D5: the same single-open-invoice lock — a
        // Verifying receipt means the renewal does not proceed
        if (await InvoiceRepo.HasVerifyingInvoice(user_id))
        {
            throw new UserException("رسید پرداخت شما در انتظار بررسی است؛ تا تعیین تکلیف آن تمدید انجام نمی‌شود.",
                $"A verifying receipt holds the purchase: user-id={user_id}");
        }

        var wallet_deduction = Math.Max(Math.Min(balance, estimate), 0);
        var payable = estimate - balance;

        var code = await InvoiceRepo.GenerateNewInvoiceCode();

        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            await InvoiceRepo.CancelOpenInvoices(user_id);

            await InvoiceRepo.Insert(new InvoiceEntity
            {
                Code = code,
                UserId = user_id,
                VpnAccountId = vpn_account_id,
                Kind = InvoiceKind.Plan,
                Title = title,
                TotalPrice = estimate,
                WalletDeduction = wallet_deduction,
                Payable = payable,
                Action = action,
                PlanId = quote?.PlanId,
                QuoteUsers = quote?.Connections,
                QuoteDays = quote?.Days,
                QuoteTraffic = quote?.TrafficBytes,
                QuoteBandwidth = quote?.Bandwidth,
                QuoteBandwidthBurst = quote?.BandwidthBurst,
                QuoteStartsOnFirstAuth = quote?.StartsOnFirstAuth,
                QuoteActivationDeadlineDays = quote?.ActivationDeadlineDays,
                ActorId = actor_id,
                Status = InvoiceStatus.Pending,
            });

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        Log.Information(
            "Plan invoice issued: user-id={0}, vpn-account-id={1}, code={2}, estimate={3}, balance={4}, deduction={5}, payable={6}, action={7}",
            user_id, vpn_account_id, code, estimate, balance, wallet_deduction, payable, action);

        await SaveIssueHistory(user_id, estimate);

        return ApiResult<int?>.Success(code);
    }

    public async Task<ApiResult<InvoiceModel?>> GetInvoice(int code)
    {
        await SelfServiceGuard.Value.EnsureCanRenew();

        var invoice = await InvoiceRepo.GetByCodeOwner(JobContext.Value.Target, code)
                      ?? throw new UserException("فاکتور مورد نظر پیدا نشد!", $"Invoice not found: code={code}");

        // Wallet fields belong to the invoice owner; they are exposed only in
        // the self view so an on-behalf viewer never sees another wallet (D6/D10).
        var self_view = JobContext.Value.Target == JobContext.Value.Username;
        var wallet_balance = self_view ? await WalletRepo.GetBalance(invoice.UserId) : 0;

        var items = new List<InvoiceItemModel>
        {
            new() { Title = invoice.Title, Value = invoice.TotalPrice },
        };

        if (invoice.WalletDeduction > 0)
        {
            items.Add(new InvoiceItemModel { Title = WalletDeductionItemTitle, Value = -invoice.WalletDeduction });
        }

        // a payable above the total means the issue-time balance was negative:
        // the receipt repays the debt with the purchase — show it as its own
        // line instead of an unexplained bump (Docs/34 D6)
        if (invoice.Payable > invoice.TotalPrice)
        {
            items.Add(new InvoiceItemModel { Title = DebtSettlementItemTitle, Value = invoice.Payable - invoice.TotalPrice });
        }

        var result = new InvoiceModel
        {
            Code = invoice.Code,
            Kind = invoice.Kind,
            Status = invoice.Status,
            TotalPrice = invoice.TotalPrice,
            WalletDeduction = invoice.WalletDeduction,
            Payable = invoice.Payable,
            WalletBalance = wallet_balance,
            AllowWallet = self_view &&
                          invoice.Kind == InvoiceKind.Plan &&
                          invoice.Status == InvoiceStatus.Pending &&
                          wallet_balance >= invoice.TotalPrice,
            HasReceipt = invoice.HasReceipt,
            Items = [.. items],
            CardInfo = [.. Options.Value.PaymentCards ?? []],
        };

        return ApiResult<InvoiceModel?>.Success(result);
    }

    public async Task<ApiResult> RegisterReceipt(int code, int amount, byte[]? image, string? file_name, string? content_type, string? text)
    {
        await SelfServiceGuard.Value.EnsureCanRenew();

        var invoice = await InvoiceRepo.GetByCodeOwner(JobContext.Value.Target, code)
                      ?? throw new UserException("فاکتور مورد نظر پیدا نشد!", $"Invoice not found: code={code}");

        var has_image = image is { Length: > 0 };
        var has_text = !string.IsNullOrEmpty(text);

        if (has_image == has_text)
        {
            throw new UserException("برای ثبت رسید باید تصویر یا متن (فقط یکی) ارسال شود!",
                $"Invalid receipt payload: code={code}, has-image={has_image}, has-text={has_text}");
        }

        if (has_text && text!.Length > 1000)
        {
            throw new UserException("متن رسید بیش از حد طولانی است!", $"Receipt text too long: {text.Length}");
        }

        if (has_image)
        {
            ValidateReceiptImage(image!, file_name, content_type);
        }

        if (invoice.Status is not (InvoiceStatus.Pending or InvoiceStatus.Delivered))
        {
            throw new UserException("این فاکتور در انتظار ثبت رسید نیست!",
                $"Invoice is not awaiting a receipt: code={code}, status={invoice.Status}");
        }

        if (invoice.Payable <= 0)
        {
            throw new UserException("این فاکتور مبلغ قابل پرداخت ندارد!", $"Invoice carries no payable: code={code}");
        }

        // the declared numeric amount must equal the invoice amount: to pay a
        // different amount the payer cancels and issues a new invoice
        // (Docs/51 §1.1)
        if (amount != invoice.Payable)
        {
            throw new UserException("مبلغ رسید باید با مبلغ فاکتور یکسان باشد!",
                $"Receipt amount differs from the invoice: code={code}, amount={amount}, payable={invoice.Payable}");
        }

        var credit = new WalletEntity
        {
            UserId = invoice.UserId,
            Amount = invoice.Payable,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Verifying,
            InvoiceCode = invoice.Code,
            Description = invoice.Title,
        };

        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            var updated = await InvoiceRepo.RegisterReceipt(invoice.Code, amount, has_image ? image : null, has_text ? text : null);

            if (updated < 1)
            {
                throw new UserException("رسید این فاکتور قبلاً ثبت شده است!",
                    $"Receipt was already registered: code={code}");
            }

            await WalletRepo.Save(credit);

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        Log.Information("Receipt registered: user-id={0}, code={1}, has-image={2}, amount={3}",
            invoice.UserId, invoice.Code, has_image, amount);

        // Docs/52 §3 rule 1: a submitted receipt is evidence awaiting review —
        // zero money effect (the Verifying credit never counts) and the
        // purchase is never run at submission; approval settles it. A
        // delivered bill keeps its purchase: the credit is what arrives late.
        // No money changed, so there is no threshold evaluation here either.

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = invoice.UserId,
            Category = EventCategory.Transaction,
            Type = EventType.Information,
            Title = "مالی",
            Description = "رسید ثبت شد.",
            Price = invoice.Payable,
        });

        return ApiResult.Success("رسید ثبت شد و در انتظار تایید است.");
    }

    public async Task<ApiResult> SettleWallet(int code)
    {
        await SelfServiceGuard.Value.EnsureCanRenew();

        var invoice = await InvoiceRepo.GetByCodeOwner(JobContext.Value.Target, code)
                      ?? throw new UserException("فاکتور مورد نظر پیدا نشد!", $"Invoice not found: code={code}");

        if (invoice.Kind != InvoiceKind.Plan || invoice.Status != InvoiceStatus.Pending)
        {
            throw new UserException("این فاکتور قابل تسویه از کیف پول نیست!",
                $"Invoice is not settle-able by wallet: code={code}, kind={invoice.Kind}, status={invoice.Status}");
        }

        return await SettlementGate.RunExclusively(invoice.UserId, () => SettleWalletCore(invoice, code));
    }

    private async Task<ApiResult> SettleWalletCore(InvoiceEntity invoice, int code)
    {
        var balance = await WalletRepo.GetBalance(invoice.UserId);

        if (balance < invoice.TotalPrice)
        {
            throw new UserException("موجودی کیف پول برای تسویه این فاکتور کافی نیست!",
                $"Wallet balance is not enough to settle: code={code}, balance={balance}, total-price={invoice.TotalPrice}");
        }

        var updated = await InvoiceRepo.TransitionStatus(invoice.Code, InvoiceStatus.Pending, InvoiceStatus.Canceled);

        if (updated < 1)
        {
            throw new UserException("این فاکتور قبلاً تسویه شده است!",
                $"Invoice status race lost: code={code}");
        }

        try
        {
            var renewal_result = await PlanApp.Value.SettlePurchase(invoice.UserId, null, invoice.Action!, invoice.Code);

            if (renewal_result.Code / 100 != 2)
            {
                throw new UserException("تسویه از کیف پول با خطا مواجه شد؛ لطفاً دوباره تلاش کنید!",
                    $"Settlement renewal was unsuccessful: code={invoice.Code}, result-code={renewal_result.Code}");
            }
        }
        catch (UserException)
        {
            await RevertToPending(invoice.Code);
            throw;
        }
        catch (Exception e)
        {
            Log.Error(e, "Settlement renewal failed: user-id={0}, code={1}", invoice.UserId, invoice.Code);

            await RevertToPending(invoice.Code);

            throw new UserException("تسویه از کیف پول با خطا مواجه شد؛ لطفاً دوباره تلاش کنید!",
                $"Settlement renewal failed: code={invoice.Code}");
        }

        // The money and the plan are delivered: closing the invoice is
        // bookkeeping — the receipt path ends on Completed too, and a wallet
        // settlement must not stay recorded as canceled (Docs/34 D4). A
        // failure here never reaches the user.
        try
        {
            if (await InvoiceRepo.TransitionStatus(invoice.Code, InvoiceStatus.Canceled, InvoiceStatus.Completed) < 1)
            {
                Log.Error("Marking the wallet-settled invoice completed failed: code={0}", invoice.Code);
            }
        }
        catch (Exception status_error)
        {
            Log.Error(status_error, "Marking the wallet-settled invoice completed failed: code={0}", invoice.Code);
        }

        // the debit may take the payer below their floor: re-evaluate the
        // financial causes and sync the servers
        var blocking = await FinancialBlocking.Evaluate([invoice.UserId]);

        await FinancialBlocking.ApplyAfterCommit(blocking, JobContext.Value.Username);

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = invoice.UserId,
            Category = EventCategory.Transaction,
            Type = EventType.Information,
            Title = "مالی",
            Description = "فاکتور از کیف پول تسویه شد.",
            Price = -invoice.TotalPrice,
        });

        return ApiResult.Success("فاکتور از کیف پول تسویه شد.");
    }

    private async Task RevertToPending(int code)
    {
        try
        {
            await InvoiceRepo.TransitionStatus(code, InvoiceStatus.Canceled, InvoiceStatus.Pending);
        }
        catch (Exception e)
        {
            Log.Error(e, "Reverting invoice status to pending failed: code={0}", code);
        }
    }

    public async Task<ApiResult> EditReceipt(int code, byte[]? image, string? file_name, string? content_type, string? text)
    {
        await SelfServiceGuard.Value.EnsureCanRenew();

        var invoice = await InvoiceRepo.GetByCodeOwner(JobContext.Value.Target, code)
                      ?? throw new UserException("فاکتور مورد نظر پیدا نشد!", $"Invoice not found: code={code}");

        var has_image = image is { Length: > 0 };
        var has_text = !string.IsNullOrEmpty(text);

        if (has_image == has_text)
        {
            throw new UserException("برای ویرایش رسید باید تصویر یا متن (فقط یکی) ارسال شود!",
                $"Invalid receipt payload: code={code}, has-image={has_image}, has-text={has_text}");
        }

        if (has_text && text!.Length > 1000)
        {
            throw new UserException("متن رسید بیش از حد طولانی است!", $"Receipt text too long: {text.Length}");
        }

        if (has_image)
        {
            ValidateReceiptImage(image!, file_name, content_type);
        }

        if (invoice.Status != InvoiceStatus.Verifying || invoice.ReceiptAt == null)
        {
            throw new UserException("این فاکتور در انتظار بررسی است و رسید آن قابل ویرایش نیست!",
                $"Receipt is not editable: code={code}, status={invoice.Status}");
        }

        // the replacement runs in place, without a History row: the evidence
        // only matters to the review that has not happened yet (Docs/51 §1.1)
        var updated = await InvoiceRepo.EditReceipt(invoice.Code, has_image ? image : null, has_text ? text : null);

        if (updated < 1)
        {
            throw new UserException("رسید این فاکتور قبلاً بررسی شده و قابل ویرایش نیست!",
                $"Receipt edit race lost: code={code}");
        }

        Log.Information("Receipt edited: user-id={0}, code={1}, has-image={2}",
            invoice.UserId, invoice.Code, has_image);

        return ApiResult.Success("رسید جایگزین شد و همچنان در انتظار تایید است.");
    }

    private async Task SaveIssueHistory(int user_id, int price)
    {
        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = user_id,
            Category = EventCategory.Transaction,
            Type = EventType.Information,
            Title = "مالی",
            Description = "فاکتور صادر شد.",
            Price = price,
        });
    }

    private int RequireUserId()
    {
        return JobContext.Value.UserId
               ?? throw new Exception("User-Id is not set in job-context!");
    }

    private void ValidateReceiptImage(byte[] image, string? file_name, string? content_type)
    {
        var max_bytes = Options.Value.ReceiptMaxBytes;

        if (image.Length > max_bytes)
        {
            throw new UserException("حجم تصویر رسید بیش از حد مجاز است!",
                $"Receipt image too large: {image.Length} > {max_bytes}");
        }

        var extension = Path.GetExtension(file_name ?? string.Empty).ToLowerInvariant();

        if (!ReceiptImageExtensions.Contains(extension))
        {
            throw new UserException("فرمت تصویر رسید مجاز نیست!",
                $"Receipt image extension is not allowed: {extension}");
        }

        var normalized_type = (content_type ?? string.Empty).ToLowerInvariant();

        if (!ReceiptImageContentTypes.Contains(normalized_type))
        {
            throw new UserException("نوع محتوای تصویر رسید مجاز نیست!",
                $"Receipt image content-type is not allowed: {content_type}");
        }
    }
}
