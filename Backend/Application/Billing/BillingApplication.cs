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
    Lazy<IAccountApplication> account_app,
    Lazy<IDebtCascadeService> debt_cascade,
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

    /// <summary>Amounts are Toman (Docs/35); the cap keeps every wallet sum far inside INT (D8) — user credits included.</summary>
    private const int MaxCreditAmount = 5_000_000;

    private static readonly string[] ReceiptImageContentTypes = ["image/jpeg", "image/png", "image/webp"];

    private static readonly string[] ReceiptImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    private IWalletRepository WalletRepo { get; } = wallet_repo;
    private IInvoiceRepository InvoiceRepo { get; } = invoice_repo;
    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;
    private Lazy<IPlanApplication> PlanApp { get; } = plan_app;
    private Lazy<IAccountApplication> AccountApp { get; } = account_app;
    private Lazy<IDebtCascadeService> DebtCascade { get; } = debt_cascade;
    private IFinancialBlockingService FinancialBlocking { get; } = financial_blocking;
    private IAccountSettlementGate SettlementGate { get; } = settlement_gate;
    private IOptions<ManagementOptions> Options { get; } = options;
    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;
    private Lazy<IJobContext> JobContext { get; } = job_context;

    public async Task<ApiResult<int?>> IssueTopUp(int value)
    {
        // amounts are Toman (Docs/35); the 5M cap keeps an int wallet column
        // and its balance sums far from the INT ceiling for monthly traffic
        if (value is < 1 or > MaxCreditAmount)
        {
            throw new UserException("مبلغ وارد شده معتبر نیست!", $"Invalid pay amount: {value}");
        }

        var user_id = (await SelfServiceGuard.Value.ResolvePayingActor()).Id;

        return await SettlementGate.RunExclusively(user_id, () => IssueTopUpCore(user_id, value));
    }

    private async Task<ApiResult<int?>> IssueTopUpCore(int user_id, int value)
    {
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

            await SaveIssueHistory(user_id, value);
            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        Log.Information("Top-Up invoice issued: user-id={0}, code={1}, value={2}", user_id, code, value);

        return ApiResult<int?>.Success(code);
    }

    public Task<ApiResult<int?>> IssuePlanInvoice(int estimate, string action, string title, int? vpn_account_id = null, PlanQuote? quote = null, int? actor_id = null)
    {
        var user_id = RequireUserId();
        return SettlementGate.RunExclusively(user_id,
            () => IssuePlanInvoiceCore(user_id, estimate, action, title, vpn_account_id, quote, actor_id));
    }

    private async Task<ApiResult<int?>> IssuePlanInvoiceCore(int user_id, int estimate, string action, string title,
        int? vpn_account_id, PlanQuote? quote, int? actor_id)
    {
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

    public async Task<ApiResult> IssueBankDeposit(int amount, byte[]? image, string? file_name, string? content_type, string? text)
    {
        var actor = await EnsureAdmin("ثبت واریز بانکی فقط برای ادمین مجاز است!", "bank deposit");

        if (amount is < 1 or > MaxCreditAmount)
        {
            throw new UserException("مبلغ وارد شده معتبر نیست!", $"Invalid bank deposit amount: {amount}");
        }

        var has_image = image is { Length: > 0 };
        var has_text = !string.IsNullOrEmpty(text);

        // the admin must hold the receipt evidence and attach it to the
        // payer's invoice (Docs/51 §1.3): image XOR text, like a receipt
        if (has_image == has_text)
        {
            throw new UserException("برای ثبت واریز بانکی باید تصویر یا متن (فقط یکی) ارسال شود!",
                $"Invalid bank deposit payload: has-image={has_image}, has-text={has_text}");
        }

        if (has_text && text!.Length > 1000)
        {
            throw new UserException("متن رسید بیش از حد طولانی است!", $"Bank deposit text too long: {text.Length}");
        }

        if (has_image)
        {
            ValidateReceiptImage(image!, file_name, content_type);
        }

        var target = await ResolveTargetPayer();

        return await SettlementGate.RunExclusively(target.Id, () => IssueCreditCore(
            target.Id, actor.Id, InvoiceKind.BankDeposit, "واریز بانکی", amount,
            has_image ? image : null, has_text ? text : null,
            "واریز بانکی ثبت و به کیف پول کاربر اضافه شد."));
    }

    public async Task<ApiResult> IssueGift(int amount)
    {
        var actor = await EnsureAdmin("ثبت هدیه فقط برای ادمین مجاز است!", "gift");

        if (amount is < 1 or > MaxCreditAmount)
        {
            throw new UserException("مبلغ وارد شده معتبر نیست!", $"Invalid gift amount: {amount}");
        }

        var target = await ResolveTargetPayer();

        return await SettlementGate.RunExclusively(target.Id, () => IssueCreditCore(
            target.Id, actor.Id, InvoiceKind.Gift, "هدیه", amount,
            null, null,
            "هدیه ثبت و به کیف پول کاربر اضافه شد."));
    }

    /// <summary>
    /// The shared core of the admin-issued credits (Docs/53 §2.4/§2.5): the
    /// invoice starts <see cref="InvoiceStatus.Completed"/> — never the review
    /// queue — with a counted credit row, and the money acts like any real
    /// credit: rejected purchases come back oldest-first and the financial
    /// causes are recomputed, all in one transaction. The single-open-invoice
    /// lock never applies to these kinds (Docs/52 D5).
    /// </summary>
    private async Task<ApiResult> IssueCreditCore(int payer_id, int actor_id, InvoiceKind kind, string title, int amount,
        byte[]? image, string? text, string success_message)
    {
        FinancialBlockingResult blocking;

        var code = await InvoiceRepo.GenerateNewInvoiceCode();

        await InvoiceRepo.DbContext.BeginTransactionAsync();

        try
        {
            await InvoiceRepo.Insert(new InvoiceEntity
            {
                Code = code,
                UserId = payer_id,
                Kind = kind,
                Title = title,
                TotalPrice = amount,
                WalletDeduction = 0,
                Payable = amount,
                Status = InvoiceStatus.Completed,
                ActorId = actor_id,
                // a Gift carries no receipt at all (Docs/53 §2.5): only the
                // bank deposit attaches its evidence to the invoice
                ReceiptAmount = kind == InvoiceKind.BankDeposit ? amount : null,
                ReceiptAt = kind == InvoiceKind.BankDeposit ? DateTime.Now : null,
                ReceiptImage = image,
                ReceiptText = text,
            });

            await WalletRepo.Save(new WalletEntity
            {
                UserId = payer_id,
                Amount = amount,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                InvoiceCode = code,
                Description = title,
                ActorId = actor_id,
            });

            // real money arrived: restore and re-evaluate like an approval
            await DebtCascade.Value.RestoreForCredit(payer_id);

            blocking = await FinancialBlocking.Evaluate([payer_id]);

            await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
            {
                Target = payer_id,
                Category = EventCategory.Transaction,
                Type = EventType.Information,
                Title = "مالی",
                Description = kind == InvoiceKind.Gift ? "هدیه ثبت شد." : "واریز بانکی ثبت شد.",
                Price = amount,
            });

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        await FinancialBlocking.ApplyAfterCommit(blocking, JobContext.Value.Username);

        Log.Information("Admin credit issued: kind={0}, user-id={1}, actor-id={2}, code={3}, amount={4}",
            kind, payer_id, actor_id, code, amount);

        return ApiResult.Success(success_message);
    }

    private async Task<PanelUserEntity> ResolveTargetPayer()
    {
        return await AccountApp.Value.GetActiveUser(JobContext.Value.Target)
               ?? throw new UserException("کاربر مورد نظر پیدا نشد یا فعال نیست!",
                   $"Credit target not found or inactive: target={JobContext.Value.Target}");
    }

    private async Task<PanelUserEntity> EnsureAdmin(string message, string operation)
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException(message, $"Admin-only operation ({operation}): actor={actor.Username}, type={actor.Type}", 403);
        }

        return actor;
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

        return await SettlementGate.RunExclusively(invoice.UserId,
            () => RegisterReceiptCore(invoice, amount, has_image ? image : null, has_text ? text : null));
    }

    private async Task<ApiResult> RegisterReceiptCore(InvoiceEntity invoice, int amount, byte[]? image, string? text)
    {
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
            var updated = await InvoiceRepo.RegisterReceipt(invoice.Code, amount, image, text);

            if (updated < 1)
            {
                throw new UserException("رسید این فاکتور قبلاً ثبت شده است!",
                    $"Receipt was already registered: code={invoice.Code}");
            }

            await WalletRepo.Save(credit);

            await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
            {
                Target = invoice.UserId,
                Category = EventCategory.Transaction,
                Type = EventType.Information,
                Title = "مالی",
                Description = "رسید ثبت شد.",
                Price = invoice.Payable,
            });

            await InvoiceRepo.DbContext.CommitAsync();
        }
        catch
        {
            await InvoiceRepo.DbContext.RollbackAsync();
            throw;
        }

        Log.Information("Receipt registered: user-id={0}, code={1}, has-image={2}, amount={3}",
            invoice.UserId, invoice.Code, image != null, amount);

        // Docs/52 §3 rule 1: a submitted receipt is evidence awaiting review —
        // zero money effect (the Verifying credit never counts) and the
        // purchase is never run at submission; approval settles it. A
        // delivered bill keeps its purchase: the credit is what arrives late.
        // No money changed, so there is no threshold evaluation here either.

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
