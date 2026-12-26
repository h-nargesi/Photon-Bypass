using Microsoft.Extensions.Options;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Application.Plan.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Management;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Plan.Timeline;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Plan;

class PlanApplication(
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IPlanStateRepository> plan_repo,
    Lazy<IPlanUsageReader> plan_usage_reader,
    IPlanPurchase plan_purchase,
    Lazy<IInvoiceRepository> invoice_repo,
    Lazy<IWalletRepository> wallet_repo,
    Lazy<IPanelUserRepository> panel_user_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    Lazy<IHistoryRepository> history_repo,
    Lazy<ISessionRadiusSyncService> session_radius_srv,
    Lazy<IAccountRadiusSyncService> account_radius_srv,
    Lazy<IServerManagementService> server_mng_srv,
    Lazy<IBillingApplication> billing_app,
    Lazy<ISelfServiceGuard> self_service_guard,
    Lazy<IXuiTrafficRebaseline> xui_traffic_rebalance,
    Lazy<IJobContext> job_context,
    Lazy<IEmailService> email_srv,
    Lazy<IAccountEntitlementService> entitlement_srv,
    Lazy<IGrantPushService> grant_push_srv,
    IGroupThreshold group_threshold,
    IOptions<ManagementOptions> options)
    : IPlanApplication
{
    /// <summary>Debt refusal of a purchase (Docs/15 review phase, D11): below the threshold, or on a blocked account.</summary>
    private const string DebtMessage = "ابتدا بدهی را تسویه کنید!";

    /// <summary>Docs/43 D8: the settlement stops when the account's usage cannot be made fresh.</summary>
    private const string SettlementUsageSyncMessage =
        "به‌روزرسانی اطلاعات مصرف حساب در حال حاضر ممکن نیست؛ لطفاً چند لحظه بعد دوباره تلاش کنید.";

    /// <summary>Docs/43 D9: the dashboard refresh found the realm's traffic sync busy.</summary>
    private const string UsageSyncBusyMessage = "چند ثانیه بعد دوباره تلاش کنید.";

    /// <summary>Docs/43 D9: the dashboard refresh could not read the account's usage.</summary>
    private const string UsageSyncFailureMessage =
        "به‌روزرسانی وضعیت مصرف در حال حاضر ممکن نیست؛ لطفاً بعداً تلاش کنید.";

    /// <summary>Docs/50 D9: the sequential queue is full — the purchase is refused at issue (and re-checked at settlement).</summary>
    private const string QueueCapMessage =
        "صف پلن‌های این حساب پر است؛ ابتدا پلن‌های در صف مصرف شوند یا با پشتیبانی تماس بگیرید.";

    /// <summary>Rows of the renewal report (Docs/30 slice 4).</summary>
    private const int ReportRowLimit = 200;

    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IPlanStateRepository> PlanRepo { get; } = plan_repo;
    private Lazy<IPlanUsageReader> PlanUsageReader { get; } = plan_usage_reader;
    private IPlanPurchase PlanPurchase { get; } = plan_purchase;
    private Lazy<IInvoiceRepository> InvoiceRepo { get; } = invoice_repo;
    private Lazy<IWalletRepository> WalletRepo { get; } = wallet_repo;
    private Lazy<IPanelUserRepository> PanelUserRepo { get; } = panel_user_repo;
    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;
    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;
    private Lazy<ISessionRadiusSyncService> SessionRadiusSrv { get; } = session_radius_srv;
    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;
    private Lazy<IServerManagementService> ServerMngSrv { get; } = server_mng_srv;
    private Lazy<IBillingApplication> BillingApp { get; } = billing_app;
    private Lazy<IXuiTrafficRebaseline> XuiTrafficRebalance { get; } = xui_traffic_rebalance;
    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;
    private Lazy<IJobContext> JobContext { get; } = job_context;
    private Lazy<IEmailService> EmailSrv { get; } = email_srv;
    private Lazy<IAccountEntitlementService> EntitlementSrv { get; } = entitlement_srv;
    private Lazy<IGrantPushService> GrantPushSrv { get; } = grant_push_srv;
    private IOptions<ManagementOptions> Options { get; } = options;
    private IGroupThreshold GroupThreshold { get; } = group_threshold;

    public async Task<ApiResult<List<RealmChoiceModel>>> GetRealms()
    {
        var states = await ServerMngSrv.Value.GetRealmsCapacityState();

        var result = states.Select(state => new RealmChoiceModel
            {
                Id = state.RealmId,
                Name = state.Name,
                Title = state.Title,
                IsSelectable = state.IsSelectableForAssignment,
            })
            .ToList();

        return ApiResult<List<RealmChoiceModel>>.Success(result);
    }

    public async Task<ApiResult<string>> SuggestUsername(string? target = null)
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        // the suggestion previews a real purchase, so the issue-time gates
        // apply here too (Docs/40 D5, Docs/42) — the endpoint never proposes
        // a username the purchase would refuse
        EnsureCanCreateAccount(actor);
        EnsureNewAccountsAllowed(actor);

        // Docs/42: the namespace root follows the owner the account is
        // created for — the on-behalf target, exactly like NewAccount
        var owner = string.IsNullOrWhiteSpace(target)
            ? actor
            : await GetOwnerUser(target);

        return ApiResult<string>.Success(await VpnAccountRepo.Value.SuggestUsername(EnsureAccountPrefix(owner)));
    }

    public async Task<ApiResult<PlanStateModel>> GetPlanState(int account_id)
    {
        await GetVisiblePlanAccount(account_id);

        return ApiResult<PlanStateModel>.Success(await BuildPlanState(account_id));
    }

    /// <summary>
    /// Docs/43 D9: syncs the account's usage from its data plane on demand, then
    /// answers its plan state. A data plane without the ability answers the
    /// current state untouched; a busy realm is a user-facing retry message.
    /// </summary>
    public async Task<ApiResult<PlanStateModel>> RefreshPlanState(int account_id)
    {
        var account = await GetVisiblePlanAccount(account_id);

        await EnsureFreshTraffic(account, "Dashboard", UsageSyncBusyMessage, UsageSyncFailureMessage);

        return ApiResult<PlanStateModel>.Success(await BuildPlanState(account_id));
    }

    /// <summary>
    /// Docs/50 phase 5 (D3): the dashboard describes the CURRENT grant — its own remaining
    /// time and traffic, percents against the grant's own limits (always 0–100) — plus a
    /// queue summary line when grants are queued behind it. Fresh through the timeline
    /// engine, never the stacked view.
    /// </summary>
    private async Task<PlanStateModel> BuildPlanState(int account_id)
    {
        var evaluation = await EntitlementSrv.Value.EvaluateAccount(account_id);
        var current = evaluation.Current;
        var now = DateTime.Now;

        Log.Information(
            "[user: {0}] session state: (account:{1}, grant:{2}, user-count:{3}, traffic-left:{4}, time-left:{5}, queue:{6})",
            JobContext.Value.Username, account_id, current?.Id, current?.Connections,
            current?.TrafficLeft, current?.EndAt is { } end ? (end - now).TotalDays : null,
            evaluation.QueuedCount);

        return new PlanStateModel
        {
            RemainsTitle = current is null ? null : GrantTitles.RemainsTitle(current, now),
            SimultaneousUserCount = current?.Connections,
            RemainsTimePercent = TimeLeftPercentOf(current, now),
            RemainsTrafficPercent = TrafficLeftPercentOf(current),
            QueueTitle = QueueTitleOf(evaluation),
        };
    }

    /// <summary>D3: the current grant's time percent (its own window).</summary>
    private static int? TimeLeftPercentOf(GrantView? current, DateTime now)
    {
        return (int?)current?.TimeLeftPercent(now);
    }

    /// <summary>D3: the current grant's traffic percent (its own quota).</summary>
    private static int? TrafficLeftPercentOf(GrantView? current)
    {
        return (int?)current?.TrafficLeftPercent();
    }

    /// <summary>
    /// D3: the queue summary line — the queued grants' count, their total days and traffic,
    /// and the whole queue's end as an upper bound («حداکثر تا …»). Null when nothing is
    /// queued behind the current grant.
    /// </summary>
    private static string? QueueTitleOf(TimelineEvaluation evaluation)
    {
        if (evaluation.QueuedCount < 1)
        {
            return null;
        }

        var parts = new List<string> { $"{evaluation.QueuedCount} پلن در صف" };

        if (evaluation.QueuedDays is { } days)
        {
            parts.Add($"{days} روز");
        }

        if (evaluation.QueuedTrafficBytes is { } traffic)
        {
            parts.Add($"{Math.Round(traffic / StaticValues.BytesInGigDouble)} گیگابایت");
        }

        var result = string.Join(" و ", parts);

        if (evaluation.TailEndAt is { } tail_end)
        {
            result += $" — حداکثر تا {tail_end.ToPersianString()}";
        }

        return result;
    }

    public async Task<ApiResult<PlanInfoModel>> GetPlanInfo(int account_id)
    {
        var account = await GetVisiblePlanAccount(account_id);

        var renew = await PlanRepo.Value.GetPlanState(account.Id);
        var data_plane_info = renew == null
            ? null
            : await ServerMngSrv.Value.GetDataPlaneInfo(account.RealmId);

        var (stale, _) = await LoadStaleness(account);

        return ApiResult<PlanInfoModel>.Success(new PlanInfoModel
        {
            Target = account.Username,
            AccountId = account.Id,
            RealmId = account.RealmId,
            RequiresRealmChoice = stale,
            SimultaneousUserCount = renew?.SimultaneousUser,
            Days = renew?.TimeLimitInDays,
            Gigabytes = renew?.GetTrafficLimitInGig(),
            Bandwidth = renew?.RateLimitInMeg,
            Kind = data_plane_info?.Kind,
            SupportsOvpnCert = data_plane_info?.SupportsOvpnCert,
            SupportsPasswordChange = data_plane_info?.SupportsPasswordChange,
            SupportsCredentialRotation = data_plane_info?.SupportsCredentialRotation,
            SupportsTrafficRefresh = data_plane_info?.SupportsTrafficRefresh,
        });
    }

    public async Task<ApiResult<List<PlanChoiceModel>>> Plans(int? account_id, int? realm_id, string? target = null)
    {
        // Same actor/owner semantics as the purchase itself (Docs/29): the
        // paying actor's group, except an admin prices the target's.
        var actor = await SelfServiceGuard.Value.ResolvePayingActor();

        VpnAccountEntity? account = null;

        if (account_id is int id)
        {
            account = await GetVisiblePlanAccount(id);
        }

        var owner = account != null
            ? await GetOwner(account)
            : target is string username ? await GetOwnerUser(username) : actor;

        // an account prices on its own realm unless the request re-picks one
        // (a stale renewal); a first purchase always names its realm
        var effective_realm = realm_id ?? account?.RealmId;
        var choices = await PlanPurchase.List(actor, owner, effective_realm);

        // Docs/39 D9: the x-ui data plane has no first-auth semantics — the
        // picker never offers such a plan there; the quote-time guard is the backstop
        if (effective_realm is int realm &&
            (await ServerMngSrv.Value.GetDataPlaneInfo(realm))?.Kind == DataPlaneKind.Xui)
        {
            choices.RemoveAll(choice => choice.StartsOnFirstAuth);
        }

        return ApiResult<List<PlanChoiceModel>>.Success([.. choices.Select(ChoiceOf)]);
    }

    private static PlanChoiceModel ChoiceOf(PricingPlanChoice plan) => new()
    {
        Id = plan.Id,
        Title = plan.Title,
        Description = plan.Description,
        DaysBase = plan.DaysBase,
        DaysCeiling = plan.DaysCeiling,
        TrafficBaseBytes = plan.TrafficBase,
        TrafficCeilingBytes = plan.TrafficCeiling,
        ConnectionsBase = plan.ConnectionsBase,
        ConnectionsCeiling = plan.ConnectionsCeiling,
        BandwidthBase = plan.BandwidthBase,
        BandwidthCeiling = plan.BandwidthCeiling,
        StartsOnFirstAuth = plan.StartsOnFirstAuth,
    };

    public async Task<ApiResult<EstimateResult>> Estimate(int? account_id, int? realm_id = null, string? target = null, byte? users = null,
        short? days = null, int? gigabytes = null, int? bandwidth = null, int? plan_id = null)
    {
        var actor = await SelfServiceGuard.Value.ResolvePayingActor();

        if (account_id is int id)
        {
            // Renewal's quote, exactly (Docs/34 D3): the same gates the
            // purchase applies and the realm follows the stale re-pick rule.
            // The payer is resolved exactly like the purchase (Docs/40 D3) so
            // an estimate never prices a purchase the renewal would refuse.
            // Pricing itself never reads the plan state (Docs/50 D12).
            var account = await GetRenewableAccount(id);
            var owner = await GetOwner(account);
            _ = await PayingUser(actor, owner);
            var evaluation = await EntitlementSrv.Value.EvaluateAccount(account.Id);
            var (stale, _) = await LoadStaleness(account, evaluation);

            // Docs/50 D9: the queue-cap refusal mirrors the purchase's
            // (D8 lifted the pending-activation refusal — a purchase queues)
            EnsureQueueCap(evaluation);

            var renewal_realm = await EffectiveRenewalRealm(account, realm_id, stale);

            var quote = await PlanPurchase.Quote(actor, owner, renewal_realm, plan_id,
                users, days, gigabytes, bandwidth);

            await EnsurePlanSupportedByRealm(quote, renewal_realm);

            return EstimateOf(quote);
        }

        // first purchase (Docs/22 D9): NewAccount's quote path without the
        // account — the realm is the picker's choice. The actor gates mirror
        // NewAccount (Docs/40 D5 + Docs/42): the ladder, the sales freeze,
        // then the owner's prefix rule.
        EnsureCanCreateAccount(actor);
        EnsureNewAccountsAllowed(actor);

        if (realm_id is not int realm)
        {
            throw new UserException("انتخاب سرور الزامی است!",
                $"Estimate without an account needs a realm: actor={actor.Username}, target={target}");
        }

        var owner_user = target is string username ? await GetOwnerUser(username) : actor;

        // Docs/42: an estimate prices exactly what the purchase would issue —
        // an owner without a prefix is refused here as well
        _ = EnsureAccountPrefix(owner_user);

        await EnsureRealmSelectable(realm);

        var new_quote = await PlanPurchase.Quote(actor, owner_user, realm, plan_id,
            users, days, gigabytes, bandwidth);

        await EnsurePlanSupportedByRealm(new_quote, realm);

        return EstimateOf(new_quote);
    }

    private static ApiResult<EstimateResult> EstimateOf(PlanQuote quote) => ApiResult<EstimateResult>.Success(new EstimateResult
    {
        Days = quote.Days,
        Gigabytes = quote.TrafficBytes / StaticValues.BytesInGigLong,
        SimultaneousUserCount = quote.Connections,
        Price = quote.Price,
    });

    public async Task<ApiResult<RenewalResult>> Renewal(int account_id, byte? count, short? days, int? gigabytes, int? realm_id,
        int? bandwidth = null, int? plan_id = null)
    {
        // The invoice and the wallet debit belong to the paying user — the
        // target for an admin buying on their behalf (Docs/29), the acting
        // user otherwise — while the renewal is applied to the target account.
        var actor = await SelfServiceGuard.Value.ResolvePayingActor();
        var account = await GetRenewableAccount(account_id);
        var owner = await GetOwner(account);
        var payer = await PayingUser(actor, owner);

        await EnsureAtOrAboveFloor(payer);

        JobContext.Value.InjectJobContext(payer.Id, payer.Username, account.Username);

        var evaluation = await EntitlementSrv.Value.EvaluateAccount(account.Id);

        var (stale, _) = await LoadStaleness(account, evaluation);

        if (stale && realm_id == null)
        {
            throw new UserException("اکانت شما مدتی غیرفعال بوده است؛ برای تمدید ابتدا سرور (realm) را انتخاب کنید!",
                $"Realm re-selection is required for a stale account (Docs/22 D6): account-id={account.Id}, user={account.Username}");
        }

        // Docs/50 D9: the queue cap is refused before the invoice exists — the
        // settlement guard is the defensive twin. Docs/50 D8 lifted the
        // pending-activation refusal (Docs/39 D5): a purchase on a pending
        // activation queues behind it.
        EnsureQueueCap(evaluation);

        var realm = await EffectiveRenewalRealm(account, realm_id, stale);

        var quote = await PlanPurchase.Quote(actor, owner, realm, plan_id,
            count, days, gigabytes, bandwidth);

        await EnsurePlanSupportedByRealm(quote, realm);

        var action = PurchaseActionBuilder.Renewal(account.Username, stale ? realm_id : null);

        var invoice_code = await BillingApp.Value.IssuePlanInvoice(quote.Price,
            action, TitleOf(quote), account.Id, quote, actor.Id);

        if (invoice_code.Code / 100 != 2)
        {
            return new ApiResult<RenewalResult>
            {
                Code = invoice_code.Code,
                Message = invoice_code.Message,
                Developer = invoice_code.Developer,
            };
        }

        return ApiResult<RenewalResult>.Success(new RenewalResult
        {
            CurrentPrice = await WalletRepo.Value.GetBalance(payer.Id),
            InvoiceCode = invoice_code.Data,
            Payer = payer.Username,
        });
    }

    public async Task<ApiResult<RenewalResult>> NewAccount(string? username, int realm_id, byte? count, short? days, int? gigabytes,
        string? target = null, int? bandwidth = null, int? plan_id = null)
    {
        var actor = await SelfServiceGuard.Value.ResolvePayingActor();

        // Docs/40 D5: only an AccountCreator or above buys a new account —
        // for itself or on behalf of anyone
        EnsureCanCreateAccount(actor);

        // Docs/42: the global sales freeze — the admin on behalf is exempt
        EnsureNewAccountsAllowed(actor);

        // Docs/20 on-behalf: the account belongs to the target user.
        // The payer follows the Docs/40 D3 matrix — the target's manager for
        // a dependent, the target itself otherwise.
        var owner = string.IsNullOrWhiteSpace(target)
            ? actor
            : await GetOwnerUser(target);

        // Docs/42: the namespace root of the new username — the owner must
        // carry a prefix (issue-time gate; the settlement never re-checks it)
        _ = EnsureAccountPrefix(owner);

        var payer = await PayingUser(actor, owner);

        await EnsureAtOrAboveFloor(payer);

        var vpn_username = await ResolveNewUsername(owner, username);

        await EnsureRealmSelectable(realm_id);

        var quote = await PlanPurchase.Quote(actor, owner, realm_id, plan_id, count, days, gigabytes, bandwidth);

        await EnsurePlanSupportedByRealm(quote, realm_id);

        JobContext.Value.InjectJobContext(payer.Id, payer.Username, owner.Username);

        var action = PurchaseActionBuilder.NewAccount(vpn_username, owner.Username, realm_id);

        var invoice_code = await BillingApp.Value.IssuePlanInvoice(quote.Price,
            action, TitleOf(quote), quote: quote, actor_id: actor.Id);

        if (invoice_code.Code / 100 != 2)
        {
            return new ApiResult<RenewalResult>
            {
                Code = invoice_code.Code,
                Message = invoice_code.Message,
                Developer = invoice_code.Developer,
            };
        }

        return ApiResult<RenewalResult>.Success(new RenewalResult
        {
            CurrentPrice = await WalletRepo.Value.GetBalance(payer.Id),
            InvoiceCode = invoice_code.Data,
            Payer = payer.Username,
        });
    }

    public async Task<ApiResult<List<RenewalReportRow>>> Renewals(string? username, string? sort)
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("گزارش تمدید فقط برای ادمین است!", $"Renewal report refused for {actor.Username}", 403);
        }

        var rows = await RenewalRepo.Value.Search(username, sort, ReportRowLimit);

        foreach (var row in rows)
        {
            row.CreatedTitle = row.Created.ToPersianString();
        }

        return ApiResult<List<RenewalReportRow>>.Success(rows);
    }

    public async Task<ApiResult<List<XuiTrafficRebaselineRow>>> RebaselineTraffic(bool dry_run = true, bool align = false)
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("بازسازی تاریخچه‌ی مصرف فقط برای ادمین است!",
                $"Traffic re-baseline refused for {actor.Username}", 403);
        }

        Log.Information("[user: {0}] traffic re-baseline started: (dry-run={1}, align={2})",
            JobContext.Value.Username, dry_run, align);

        var rows = await XuiTrafficRebalance.Value.Run(dry_run, align);

        Log.Information("[user: {0}] traffic re-baseline finished: (accounts={1}, inserts={2}, alignments={3})",
            JobContext.Value.Username, rows.Count,
            rows.Count(row => row.Action.Contains("legacy-inserted")),
            rows.Count(row => row.Action.StartsWith("aligned") && !row.Action.Contains("dry-run")));

        return ApiResult<List<XuiTrafficRebaselineRow>>.Success(rows);
    }

    public async Task<ApiResult<RenewalResult>> SettlePurchase(int payer_user_id, int? payment_id, string action, int invoice_code)
    {
        var purchase = PurchaseActionParser.Parse(action);
        var settled = await ReadQuote(invoice_code);
        var limits = PurchaseLimits.From(settled, purchase);

        var payer = await PanelUserRepo.Value.GetActiveUser(payer_user_id)
                    ?? throw new UserException("کاربر مورد نظر پیدا نشد!",
                        $"Payer user not found or inactive: id={payer_user_id}");

        var actor_note = await ActorNoteOf(settled, payer);

        if (purchase.IsNewAccount)
        {
            JobContext.Value.InjectJobContext(payer.Id, payer.Username, payer.Username);

            var owner = purchase.Owner == null
                ? payer
                : await GetOwnerUser(purchase.Owner);

            return await PurchaseNewAccount(owner, payer, purchase.Target, purchase.RealmId, payment_id, limits, settled, actor_note);
        }

        var account = await VpnAccountRepo.Value.GetAccount(purchase.Target)
                    ?? throw new UserException("اکانت VPN مورد نظر پیدا نشد!",
                        $"VPN account not found: username={purchase.Target}");

        JobContext.Value.InjectJobContext(payer.Id, payer.Username, account.Username);

        return await RenewalCore(account, payer, purchase.RealmId, payment_id, limits, settled, actor_note);
    }

    private async Task<ApiResult<RenewalResult>> PurchaseNewAccount(PanelUserEntity owner, PanelUserEntity payer, string vpn_username, int? realm_id,
        int? payment_id, PurchaseLimits limits, InvoiceEntity settled, string? actor_note)
    {
        // D9: the VPN account and its first renewal are created together, in
        // one transaction with the radius sync — no VPN account without a plan.
        // Docs/42 D6: the username was fixed when the invoice was issued —
        // the settlement re-checks only its shape and global uniqueness,
        // never its base (the owner's prefix may have changed or been
        // cleared mid-flight; a paid invoice must still deliver).
        var resolved_username = await ResolveSettlementUsername(vpn_username);

        if (realm_id is not int new_realm)
        {
            throw new UserException("انتخاب سرور برای ساخت اکانت جدید الزامی است!",
                $"A new-account settlement without a realm: owner={owner.Username}, username={resolved_username}");
        }

        await EnsureRealmSelectable(new_realm);

        var account = new VpnAccountEntity
        {
            UserId = owner.Id,
            RealmId = new_realm,
            Username = resolved_username,
            VpnPassword = HashHandler.GenerateHashCode(),
        };

        var renewal = new RenewalEntity
        {
            VpnAccountId = account.Id,
            TimeLimitInDays = limits.Days,
            TrafficLimit = limits.TrafficBytes,
            RateLimitInMeg = limits.Bandwidth,
            RateLimitBurstInMeg = limits.Burst,
            SimultaneousUser = limits.Users,
            WalletCredit = payment_id,
            FirstAuth = limits.StartsOnFirstAuth,
            // Docs/50 D8: the deadline days ride the row — a queued first-auth grant's
            // deadline counts from the moment it actually reaches the head
            ActivationDeadlineDays = limits.StartsOnFirstAuth ? limits.ActivationDeadlineDays : null,
            // Docs/50 D1: the first grant of a new account is born the head
            State = RenewalState.Active,
        };

        EnsureFirstAuthLimits(limits);

        // first plan of the account: expiry starts now, the quota is its own share;
        // Docs/39 D1: a first-auth plan starts as the activation deadline instead —
        // the real expiry is corrected once from the router's end-time
        // Docs/39 D1: a first-auth plan stores its activation deadline; an ordinary grant's
        // window derives from its start + days (no merged projection since 2026-12-26)
        renewal.ExpirationDate = renewal.FirstAuth
            ? DateTime.Now.AddDays(limits.ActivationDeadlineDays!.Value)
            : null;

        // the price was fixed when the invoice was issued (Docs/29): the
        // settlement never quotes again
        var estimate = settled.TotalPrice;
        var balance = await WalletRepo.Value.GetBalance(payer.Id);

        if (payer.CheckMoneyNeed(balance, estimate, out _))
        {
            throw new UserException("موجودی کیف پول برای اجرای این خرید کافی نیست!",
                $"Settlement new-account with money-need: owner={owner.Username}, payer={payer.Username}, username={resolved_username}, balance={balance}, estimate={estimate}");
        }

        Log.Information(@"
[user: {0}] New VPN account purchase:
    payer=(user:{2}, balance:{3})
    request=(username:{1}, realm:{4}, connections:{5}, days:{6}, gigabytes:{7}, bandwidth:{8}, estimate:{9})
",
            JobContext.Value.Username, resolved_username, payer.Username, balance, new_realm,
            limits.Users, limits.Days, limits.TrafficBytes / StaticValues.BytesInGigLong, limits.Bandwidth, estimate);

        await PanelUserRepo.Value.DbContext.BeginTransactionAsync();

        try
        {
            await VpnAccountRepo.Value.Save(account);

            var wallet_debit = new WalletEntity
            {
                UserId = payer.Id,
                Amount = estimate,
                Direction = BalanceDirection.Debit,
                Status = BalanceStatus.Completed,
                InvoiceCode = settled.Code,
                ActorId = settled.ActorId,
                Description = renewal.GetPlanTitle(),
            };
            await WalletRepo.Value.Save(wallet_debit);

            renewal.VpnAccountId = account.Id;
            renewal.WalletDebit = wallet_debit.Id;

            // Docs/50 phase 7: the first grant of a new account is its head — its usage
            // offset is the account's cumulative usage (normally zero)
            renewal.UsageAtStart = (await PlanUsageReader.Value.GetUsage(account.Id))?.TrafficUsed ?? 0;

            await RenewalRepo.Value.Save(renewal);

            // Docs/50 D8: the push rule — the head is pushed and stamped AppliedAt
            await GrantPushSrv.Value.PushEligible(account);

            await PanelUserRepo.Value.DbContext.CommitAsync();
        }
        catch
        {
            try
            {
                await PanelUserRepo.Value.DbContext.RollbackAsync();
            }
            catch (Exception rollback_error)
            {
                Log.Error(rollback_error, "New-account rollback failed: user={0}, username={1}", payer.Username, resolved_username);
            }

            try
            {
                await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
                {
                    Target = payer.Id,
                    VpnAccountId = account.Id,
                    Category = EventCategory.Renewal,
                    Type = EventType.Error,
                    Title = "اکانت جدید",
                    Description = "خطا در ساخت اکانت جدید!",
                });
            }
            catch (Exception history_error)
            {
                Log.Error(history_error, "Saving new-account failure history failed: user={0}, username={1}", payer.Username, resolved_username);
            }

            throw;
        }

        await SaveAccountSuccessHistory(account, $"اکانت جدید ساخته شد{ActorSuffix(actor_note)}.", renewal.GetPlanTitle());

        await NotifyRenewalSuccess(owner, renewal, estimate);

        Log.Information("[user: {0}] New VPN account purchase finished: ({1}, connections:{2}, days:{3}, gigabytes:{4}, bandwidth:{5})",
            JobContext.Value.Username, resolved_username, limits.Users, limits.Days, limits.TrafficBytes / StaticValues.BytesInGigLong,
            limits.Bandwidth);

        return ApiResult<RenewalResult>.Success(new RenewalResult
        {
            CurrentPrice = balance - estimate,
        });
    }

    private async Task<ApiResult<RenewalResult>> RenewalCore(VpnAccountEntity account, PanelUserEntity payer, int? realm_id,
        int? payment_id, PurchaseLimits limits, InvoiceEntity settled, string? actor_note)
    {
        if (payer.Status == PanelUserStatus.Deactivated)
        {
            throw new UserException("کاربر غیرفعال است!", $"payer is inactive: target={payer.Username}");
        }

        // D-A: a suspended VPN account keeps portal access but must not renew
        // — reactivation is a management-only operation
        if (account.Status == VpnAccountStatus.Suspended)
        {
            throw new UserException("سرویس VPN شما توسط مدیریت غیرفعال است؛ برای تمدید ابتدا با مدیر خود تماس بگیرید!",
                $"Renewal refused for a suspended VPN account (Docs/20 D13): target={account.Username}");
        }

        // Docs/15 review phase: a debt-blocked account renews only after the
        // wallet debt is settled — the cascade unblocks it, never this path
        if (account.Status == VpnAccountStatus.Blocked)
        {
            throw new UserException(DebtMessage,
                $"Renewal refused for a debt-blocked VPN account (Docs/15 D11): target={account.Username}");
        }

        // Docs/43 D1/D8: the stacking input must be real — the account's usage is
        // synced from its data plane right before the remaining is read, and a
        // sync that cannot be made stops the settlement before anything is written
        await EnsureFreshTrafficForSettlement(account);

        // Docs/46 D1: the traffic-remaining input of the evaluation comes from the
        // per-data-plane decision source (IPlanUsageReader — the renewal columns
        // for x-ui after the settlement's fresh sync), never from the view alone:
        // a migrated renewal can carry a seeded TrafficUsed the view's TrafficData
        // sum has never seen. The view stays the fallback for data planes whose
        // truth is the view (User Manager / RadiusDesk).
        var usage = await PlanUsageReader.Value.GetUsage(account.Id);

        // Docs/50 phase 5: the sequential timeline of the account decides the
        // append — a purchase behind an unconsumed grant (a pending first-auth
        // head included, D8) is QUEUED, one on a spent timeline becomes the head
        var timeline_rows = await RenewalRepo.Value.GetTimelineByAccount(account.Id);
        var evaluation = PlanTimeline.Evaluate(AccountEntitlementService.MapFacts(timeline_rows, usage), DateTime.Now);

        // the queue cap is re-checked defensively — the queue may have grown
        // since the invoice was issued (D9)
        EnsureQueueCap(evaluation);

        var renew = new RenewalEntity
        {
            VpnAccountId = account.Id,
            TimeLimitInDays = limits.Days,
            TrafficLimit = limits.TrafficBytes,
            RateLimitInMeg = limits.Bandwidth,
            RateLimitBurstInMeg = limits.Burst,
            SimultaneousUser = limits.Users,
            WalletCredit = payment_id,
            FirstAuth = limits.StartsOnFirstAuth,
            // Docs/50 D8: the deadline days ride the row — a queued first-auth grant's
            // deadline counts from the moment it actually reaches the head
            ActivationDeadlineDays = limits.StartsOnFirstAuth ? limits.ActivationDeadlineDays : null,
            State = evaluation.HasUsableGrant ? RenewalState.Queued : RenewalState.Active,
        };

        EnsureFirstAuthLimits(limits);

        // the new grant's own fact, appended behind the timeline (D1): the
        // projection answers come from the evaluation WITH the appended row
        var now = DateTime.Now;
        var head_end = evaluation.Current?.EndAt;
        DateTime? fa_deadline = renew.FirstAuth
            ? LaterOf(now, head_end).AddDays(limits.ActivationDeadlineDays!.Value)
            : null;

        // Docs/50 phase 7 (2026-12-26): the merged projection is retired — the push paths
        // read the current grant itself. ExpirationDate keeps one meaning on a sequential
        // row: a first-auth grant's activation deadline (Docs/39 D1, amended D8 — counted
        // from the head's actual end while queued), corrected to the real expiry once the
        // activation is observed. An ordinary grant's window derives from its start + days.
        renew.ExpirationDate = fa_deadline;

        // a grant that becomes the head at once starts counting usage from now
        if (renew.State == RenewalState.Active)
        {
            renew.UsageAtStart = usage?.TrafficUsed ?? 0;
        }

        var (stale, _) = await LoadStaleness(account, evaluation);

        if (stale && realm_id == null)
        {
            throw new UserException("اکانت شما مدتی غیرفعال بوده است؛ برای تمدید ابتدا سرور (realm) را انتخاب کنید!",
                $"Realm re-selection is required for a stale account (Docs/22 D6): account-id={account.Id}, user={account.Username}");
        }

        if (stale && realm_id.HasValue)
        {
            await EnsureRealmSelectable(realm_id.Value);
        }

        // the price was fixed when the invoice was issued (Docs/29): the
        // settlement never quotes again
        var estimate = settled.TotalPrice;
        var balance = await WalletRepo.Value.GetBalance(payer.Id);

        if (payer.CheckMoneyNeed(balance, estimate, out _))
        {
            throw new UserException("موجودی کیف پول برای اجرای این تمدید کافی نیست!",
                $"Settlement renewal with money-need: payer={payer.Username}, target={account.Username}, balance={balance}, estimate={estimate}");
        }

        Log.Information(@"
[user: {0}] Plan current state:
    account=(user:{11}, balance:{9})
    purchase=(taget:{1}, connections:{2}, days:{3}, gigabytes:{4}, bandwidth:{12}, estimate:{10})
    current=(grant:{5}, left-days:{6}, left-gigabytes:{8}, queue:{13})
",
            JobContext.Value.Username,
            account.Username, limits.Users, limits.Days, limits.TrafficBytes / StaticValues.BytesInGigLong,
            evaluation.Current?.Id, evaluation.Current?.EndAt is { } current_end ? (current_end - now).TotalDays : null,
            evaluation.Current?.TrafficLeft is { } current_left ? current_left / StaticValues.BytesInGigDouble : null,
            balance, estimate,
            payer.Username, limits.Bandwidth, evaluation.QueuedCount);

        await VpnAccountRepo.Value.DbContext.BeginTransactionAsync();

        // Docs/31 D3: whether this settlement revives a Deactivated account
        // (stamped into the success history after the commit)
        var revived = account.Status == VpnAccountStatus.Deactivated;

        try
        {
            var wallet_debit = new WalletEntity
            {
                UserId = payer.Id,
                Amount = estimate,
                Direction = BalanceDirection.Debit,
                Status = BalanceStatus.Completed,
                InvoiceCode = settled.Code,
                ActorId = settled.ActorId,
                Description = renew.GetPlanTitle(),
            };
            await WalletRepo.Value.Save(wallet_debit);

            balance -= estimate;

            renew.WalletDebit = wallet_debit.Id;

            await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
            {
                Target = payer.Id,
                VpnAccountId = account.Id,
                Category = EventCategory.Transaction,
                Type = EventType.Information,
                Title = "مالی",
                Description = $"از حساب کم شد{ActorSuffix(actor_note)}.",
                Price = -estimate,
            });

            await RenewalRepo.Value.Save(renew);

            // Docs/31 D3: revival — the CAS move keeps a concurrent
            // set-account-status honest; the in-memory flip after it lets
            // the radius sync below see the account as Active.
            if (revived)
            {
                await VpnAccountRepo.Value.SetStatusFrom([account.Id], VpnAccountStatus.Deactivated, VpnAccountStatus.Active);
                account.Status = VpnAccountStatus.Active;
            }

            if (stale && realm_id is int new_realm)
            {
                // D6: username and the current grant migrate to the user-chosen realm; the
                // migrated grant counts as applied on the new realm
                await AccountRadiusSrv.Value.MigrateUserRealm(account, new_realm, renew);
                await VpnAccountRepo.Value.Save(account);
                await RenewalRepo.Value.MarkApplied(renew.Id, DateTime.Now);
            }
            else
            {
                // Docs/50 D8 (2026-12-26): the push rule — a queued ordinary grant is not
                // pushed; the head, and a first-auth grant whose predecessors are all
                // applied, are pushed and stamped AppliedAt
                await GrantPushSrv.Value.PushEligible(account);
            }

            await VpnAccountRepo.Value.DbContext.CommitAsync();
        }
        catch
        {
            try
            {
                await VpnAccountRepo.Value.DbContext.RollbackAsync();
            }
            catch (Exception rollback_error)
            {
                Log.Error(rollback_error, "Renewal rollback failed: target={0}", account.Username);
            }

            try
            {
                await AccountRadiusSrv.Value.DeactivateUsers([account.Username]);
            }
            catch (Exception compensation_error)
            {
                Log.Error(compensation_error,
                    "RADIUS-COMPENSATION-FAILED: radius deactivation after renewal rollback failed: target={0}",
                    account.Username);
            }

            try
            {
                await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
                {
                    Target = account.UserId,
                    VpnAccountId = account.Id,
                    Category = EventCategory.Renewal,
                    Type = EventType.Error,
                    Title = "تمدید",
                    Description = "خطا در تمدید پلن!",
                });
            }
            catch (Exception history_error)
            {
                Log.Error(history_error, "Saving renewal failure history failed: target={0}", account.Username);
            }

            throw;
        }

        // The wallet debit, the renewal and the radius sync are committed at
        // this point: everything below is best-effort. A failure must not
        // propagate — the settlement callers (SettleWalletCore /
        // RunRenewalAfterReceipt) would revert the invoice to pending or tell
        // the user the payment failed although the plan is already active and
        // the money is gone.
        try
        {
            // compare the plans, not the request: an unlimited new plan has no
            // connection count and never closes the user's sessions. A QUEUED
            // grant's count applies when it runs (Docs/50 D6), so only a grant
            // that became the head shrinks the live count — against the head
            // it replaced (the timeline's first segment, ended or active)
            if (renew.State != RenewalState.Queued &&
                ShrankConnections(evaluation.Segments.FirstOrDefault()?.Connections, renew.SimultaneousUser))
            {
                Log.Information("""
                                [user: {0}] Plan renewal change user count: (closing connections)
                                    change=(taget:{1}, user-count:{2}, to:{3})
                                """,
                    JobContext.Value.Username, account.Username, evaluation.Segments.FirstOrDefault()?.Connections, renew.SimultaneousUser);

                await SessionRadiusSrv.Value.CloseConnectionByUsername(account.RealmId, account.Username);
            }
        }
        catch (Exception post_commit_error)
        {
            Log.Error(post_commit_error,
                "Closing connections after renewal commit failed: target={0}", account.Username);
        }

        await SaveAccountSuccessHistory(account, $"پلن تمدید شد{ActorSuffix(actor_note)}{(revived ? " و اکانت دوباره فعال شد" : string.Empty)}.", renew.GetPlanTitle());

        try
        {
            await ServerMngSrv.Value.CheckUserServerBalance();
        }
        catch (Exception post_commit_error)
        {
            Log.Error(post_commit_error,
                "Server capacity check after renewal commit failed: target={0}", account.Username);
        }

        var owner = await PanelUserRepo.Value.GetActiveUser(account.UserId)
                     ?? throw new UserException("کاربر پیدا نشد!", $"Owner not found or inactive: id={account.UserId}");

        await NotifyRenewalSuccess(owner, renew, estimate);

        Log.Information("[user: {0}] Plan renewal finished: ({1}, connections:{2}, days:{3}, gigabytes:{4}, bandwidth:{5})",
            JobContext.Value.Username, account.Username, renew.SimultaneousUser, renew.TimeLimitInDays,
            renew.GetTrafficLimitInGig(), renew.RateLimitInMeg);

        return ApiResult<RenewalResult>.Success(new RenewalResult
        {
            CurrentPrice = balance,
        });
    }

    /// <summary>
    /// Sessions are closed only when a limited plan shrinks: an unlimited new
    /// plan (null) never closes them, and an unlimited previous one had no
    /// count to shrink from.
    /// </summary>
    private static bool ShrankConnections(byte? before, byte? after)
    {
        return before.HasValue && after.HasValue && after.Value < before.Value;
    }

    private async Task SaveAccountSuccessHistory(VpnAccountEntity account, string description, string value)
    {
        try
        {
            await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
            {
                Target = account.UserId,
                VpnAccountId = account.Id,
                Category = EventCategory.Renewal,
                Type = EventType.Success,
                Title = "تمدید",
                Description = description,
                Value = value,
            });
        }
        catch (Exception post_commit_error)
        {
            Log.Error(post_commit_error,
                "Saving renewal success history failed: target={0}", account.Username);
        }
    }

    private async Task NotifyRenewalSuccess(PanelUserEntity payer, RenewalEntity renew, int estimate)
    {
        try
        {
            // the confirmation goes to the plan owner, not necessarily the payer
            // (Docs/20 payer=actor)
            if (payer.EmailAddress != null)
            {
                // Docs/39 D8: a pending first-auth plan has no expiry yet — the
                // email says what starts it and the deadline it must start by
                var expiry_title = renew.FirstAuth && renew.ActivationDate == null
                    ? $"شروع با اولین اتصال (مهلت تا {renew.ExpirationDate:yyyy/MM/dd HH:mm})"
                    : renew.ExpirationDate?.ToString("yyyy/MM/dd HH:mm") ?? string.Empty;

                await EmailSrv.Value.SendRenewalSuccessEmail(payer.Fullname, payer.EmailAddress,
                    renew.GetPlanTitle(), estimate, expiry_title);
            }
        }
        catch (Exception post_commit_error)
        {
            Log.Error(post_commit_error,
                "Sending renewal success email failed: target={0}", payer.Username);
        }
    }

    /// <summary>
    /// Docs/50 D9: the queue cap — a purchase that would queue more grants than
    /// <c>ManagementOptions:MaxQueuedGrants</c> is refused with a friendly message
    /// (cancel-and-rebuy, D5, or consuming the queue stays the way to change it).
    /// Checked at issue time and re-checked defensively at settlement.
    /// </summary>
    private void EnsureQueueCap(TimelineEvaluation evaluation)
    {
        if (evaluation.QueuedCount >= Options.Value.MaxQueuedGrants)
        {
            throw new UserException(QueueCapMessage,
                $"The sequential queue is full (Docs/50 D9): queued={evaluation.QueuedCount}, cap={Options.Value.MaxQueuedGrants}");
        }
    }

    /// <summary>
    /// The pending grant's own fact (Docs/50 D1): its own limits, a first-auth deadline
    /// counted from the head's actual end while queued (D8), and no usage yet.
    /// </summary>
    private static PlanGrantFacts NewGrantFacts(RenewalEntity renew, DateTime? fa_deadline) => new()
    {
        Id = renew.Id,
        Created = renew.Created,
        Days = renew.TimeLimitInDays,
        TrafficBytes = renew.TrafficLimit,
        Connections = renew.SimultaneousUser,
        Bandwidth = renew.RateLimitInMeg,
        FirstAuth = renew.FirstAuth,
        DeadlineAt = fa_deadline,
    };

    /// <summary>
    /// Docs/39 D11: the quote snapshot must be complete for a first-auth
    /// settlement — a finite time window and the activation deadline.
    /// </summary>
    private static void EnsureFirstAuthLimits(PurchaseLimits limits)
    {
        if (!limits.StartsOnFirstAuth) return;

        if (limits.Days == null || limits.ActivationDeadlineDays is not { } deadline || deadline < 1)
        {
            throw new UserException("اطلاعات پلن «شروع با اولین اتصال» کامل نیست!",
                $"A first-auth settlement needs finite Days and an activation deadline (Docs/39 D11): days={limits.Days}, deadline={limits.ActivationDeadlineDays}");
        }
    }

    /// <summary>
    /// Docs/39 D9: the x-ui data plane has no first-auth semantics — the plan
    /// is refused before the invoice is issued; the adapter throw is the last
    /// line of defense.
    /// </summary>
    private async Task EnsurePlanSupportedByRealm(PlanQuote quote, int realm_id)
    {
        if (!quote.StartsOnFirstAuth) return;

        var kind = (await ServerMngSrv.Value.GetDataPlaneInfo(realm_id))?.Kind;

        if (kind == DataPlaneKind.Xui)
        {
            throw new UserException("پلن «شروع با اولین اتصال» روی سرورهای x-ui قابل خرید نیست!",
                $"A first-auth plan cannot be purchased on an x-ui realm (Docs/39 D9): realm-id={realm_id}, plan={quote.PlanId}");
        }
    }

    /// <summary>
    /// D6 staleness probe, amended by Docs/50 D10: the realm re-pick is required only when
    /// the account is inactive for <see cref="ManagementOptions.RealmReassignInactivityDays"/>
    /// days AND has no unconsumed grant — a remainder never has to move between realms. No
    /// recorded activity is NOT stale — a freshly purchased account must renew without a
    /// realm re-pick (the radius-side abandonment sweep, not this gate, owns never-used
    /// accounts).
    /// </summary>
    private async Task<(bool Stale, DateTime? LastActivity)> LoadStaleness(VpnAccountEntity account)
    {
        return await LoadStaleness(account, await EntitlementSrv.Value.EvaluateAccount(account.Id));
    }

    private async Task<(bool Stale, DateTime? LastActivity)> LoadStaleness(
        VpnAccountEntity account, TimelineEvaluation evaluation)
    {
        var current_usage = await PlanUsageReader.Value.GetUsage(account.Id);
        var current_state = await PlanRepo.Value.GetPlanState(account.Id);
        var last_activity = current_usage?.LastActiveTime ?? current_state?.LastConnectTime;

        var inactive = last_activity < DateTime.Now.AddDays(-Options.Value.RealmReassignInactivityDays);

        return (inactive && !evaluation.HasUsableGrant, last_activity);
    }

    /// <summary>
    /// Docs/43: syncs the account's usage from its data plane on demand. A data
    /// plane without the ability and an account that is fresh enough both let the
    /// caller proceed; a busy realm and a failed read become user-facing errors.
    /// </summary>
    private async Task EnsureFreshTraffic(VpnAccountEntity account, string caller, string busy_message, string failure_message)
    {
        TrafficRefreshOutcome outcome;

        try
        {
            outcome = await SessionRadiusSrv.Value.RefreshAccountTraffic(account);
        }
        catch (Exception error)
        {
            Log.Error(error, "{0} usage sync failed: (account-id={1}, user={2})", caller, account.Id, account.Username);

            throw new UserException(failure_message, error);
        }

        if (outcome == TrafficRefreshOutcome.Busy)
        {
            throw new UserException(busy_message,
                $"The realm's traffic sync stayed busy for the whole wait: (account-id={account.Id}, user={account.Username})");
        }

        Log.Information("[user: {0}] {1} usage sync: (account:{2}, outcome:{3})",
            JobContext.Value.Username, caller, account.Username, outcome);
    }

    /// <summary>Docs/43 D8: the settlement is fail-closed — nothing is written while the usage is not fresh.</summary>
    private Task EnsureFreshTrafficForSettlement(VpnAccountEntity account)
    {
        return EnsureFreshTraffic(account, "Settlement", SettlementUsageSyncMessage, SettlementUsageSyncMessage);
    }

    /// <summary>
    /// Portal-visible check only — suspended and deactivated accounts still
    /// read their plan state (Docs/31 D3: the revival renewal needs it).
    /// </summary>
    private async Task<VpnAccountEntity> GetVisiblePlanAccount(int account_id)
    {
        return await VpnAccountRepo.Value.GetAccount(account_id)
               ?? throw new UserException("اکانت VPN پیدا نشد!",
                   $"VPN account not found: id={account_id}");
    }

    private async Task<VpnAccountEntity> GetRenewableAccount(int account_id)
    {
        var account = await GetVisiblePlanAccount(account_id);

        if (account.Status == VpnAccountStatus.Suspended)
        {
            throw new UserException("سرویس VPN شما توسط مدیریت غیرفعال است!",
                $"VPN account is suspended (Docs/20 D13): id={account_id}, user={account.Username}");
        }

        if (account.Status == VpnAccountStatus.Blocked)
        {
            throw new UserException(DebtMessage,
                $"VPN account is debt-blocked (Docs/15 D11): id={account_id}, user={account.Username}");
        }

        // Docs/31 D3: Deactivated is no longer terminal here — issuing the
        // revival invoice is allowed; the settlement reactivates the account.
        // A 40-day-abandoned account is always stale, so the realm choice is
        // forced right after in Renewal/RenewalCore.

        return account;
    }

    /// <summary>
    /// D11 (Docs/15 review phase): while the payer's counted balance is below
    /// the payer's group floor (<c>Threshold ?? 0</c>, Docs/28) no renewal and
    /// no new-account purchase is issued; a top-up stays the way out. The
    /// in-depth twin for an already-issued invoice is the money-need check of
    /// the settlement.
    /// </summary>
    private async Task EnsureAtOrAboveFloor(PanelUserEntity payer)
    {
        var balance = await WalletRepo.Value.GetBalance(payer.Id);
        var floor = await GroupThreshold.PurchaseFloor(payer.Id);

        if (balance < floor)
        {
            throw new UserException(DebtMessage,
                $"Purchase refused below the wallet threshold (Docs/15 D11): payer={payer.Username}, balance={balance}");
        }
    }

    private async Task<PanelUserEntity> GetOwner(VpnAccountEntity account)
    {
        return await PanelUserRepo.Value.GetActiveUser(account.UserId)
               ?? throw new UserException("کاربر پیدا نشد!", $"Owner not found or inactive: id={account.UserId}");
    }

    private async Task<PanelUserEntity> GetOwnerUser(string username)
    {
        var owner = await PanelUserRepo.Value.GetUser(username)
                    ?? throw new UserException("کاربر مورد نظر پیدا نشد!", $"Owner user not found: {username}");

        if (owner.Status == PanelUserStatus.Deactivated)
        {
            throw new UserException("کاربر مورد نظر غیرفعال است!", $"Owner user is inactive: {username}");
        }

        return owner;
    }

    /// <summary>
    /// Resolves the VPN username for a new account (D3, base = the owner's
    /// account prefix since Docs/42): validates the user-supplied value or
    /// falls back to the system suggestion. The rule follows the
    /// <paramref name="owner"/> the account is created for. The uniqueness
    /// re-check happens at insert time through the unique index — a
    /// concurrent claim surfaces as a friendly 409.
    /// </summary>
    private async Task<string> ResolveNewUsername(PanelUserEntity owner, string? username)
    {
        var prefix = EnsureAccountPrefix(owner);

        if (string.IsNullOrWhiteSpace(username))
        {
            return await VpnAccountRepo.Value.SuggestUsername(prefix);
        }

        AccountBusiness.ValidateVpnUsername(prefix, username);

        if (await VpnAccountRepo.Value.GetAccount(username) != null)
        {
            throw new UserException("این نام کاربری VPN قبلا استفاده شده است!",
                $"VPN username already taken (Docs/22 D3): {username}", 409);
        }

        return username;
    }

    /// <summary>
    /// Docs/42 D6: the settlement of an issued new-account invoice takes the
    /// username the invoice carries — its shape and global uniqueness are
    /// re-checked, its base never: a prefix change (or clear) between issue
    /// and settlement must not break a paid delivery.
    /// </summary>
    private async Task<string> ResolveSettlementUsername(string vpn_username)
    {
        AccountBusiness.ValidateVpnUsernameShape(vpn_username);

        if (await VpnAccountRepo.Value.GetAccount(vpn_username) != null)
        {
            throw new UserException("این نام کاربری VPN قبلا استفاده شده است!",
                $"VPN username already taken (Docs/22 D3): {vpn_username}", 409);
        }

        return vpn_username;
    }

    /// <summary>
    /// Docs/34 D3: the realm a renewal/estimate prices on. A realm counts
    /// only while the account is stale (the D6 re-pick) — on a fresh account
    /// it is dropped, exactly like the settlement ignores it there, so a plan
    /// is never priced for realm X and delivered on realm Y. A stale re-pick
    /// must still be selectable at issue time, like every new account.
    /// </summary>
    private async Task<int> EffectiveRenewalRealm(VpnAccountEntity account, int? realm_id, bool stale)
    {
        if (!stale)
        {
            if (realm_id.HasValue)
            {
                Log.Information("[user: {0}] realm {1} dropped on a non-stale renewal: account-id={2}",
                    JobContext.Value.Username, realm_id, account.Id);
            }

            return account.RealmId;
        }

        var realm = realm_id ?? account.RealmId;

        if (realm_id.HasValue)
        {
            await EnsureRealmSelectable(realm);
        }

        return realm;
    }

    private async Task EnsureRealmSelectable(int realm_id)
    {
        var realms = await ServerMngSrv.Value.GetRealmsCapacityState();
        var realm = realms.FirstOrDefault(state => state.RealmId == realm_id);

        if (realm is not { IsSelectableForAssignment: true })
        {
            throw new UserException("این سرور در حال حاضر قابل انتخاب نیست؛ لطفاً سرور دیگری انتخاب کنید!",
                $"Realm is not selectable (Docs/22 D4): realm-id={realm_id}");
        }
    }

    /// <summary>
    /// Docs/40 D5: a new VPN account needs an AccountCreator or above — for
    /// itself or on behalf of anyone. A Customer renews but never buys a
    /// first account; a dependent is served by its manager or the admin.
    /// </summary>
    private static void EnsureCanCreateAccount(PanelUserEntity actor)
    {
        if (!actor.Type.AtLeast(PanelUserType.AccountCreator))
        {
            throw new UserException("ساخت اکانت جدید برای این حساب فعال نیست!",
                $"A new VPN account needs an AccountCreator (Docs/40 D5): actor={actor.Username}, type={actor.Type}", 403);
        }
    }

    /// <summary>
    /// Docs/42: the global new-account sales freeze. While
    /// <c>ManagementOptions:AllowNewAccount</c> is off, issuing a new VPN
    /// account (first or additional, self or on behalf) is refused for every
    /// non-admin actor — the admin keeps the on-behalf tool. Renewals,
    /// top-ups and the settlement of issued invoices never pass here.
    /// </summary>
    private void EnsureNewAccountsAllowed(PanelUserEntity actor)
    {
        if (actor.Type != PanelUserType.Admin && !Options.Value.AllowNewAccount)
        {
            throw new UserException("ساخت اکانت جدید در حال حاضر غیرفعال است!",
                $"New-account purchases are frozen (ManagementOptions:AllowNewAccount, Docs/42): actor={actor.Username}, type={actor.Type}", 403);
        }
    }

    /// <summary>
    /// Docs/42: the owner's namespace root — a new VPN account needs the
    /// account owner to carry a prefix. NULL is the admin's deliberate
    /// freeze (set-prefix), orthogonal to the ladder: a capable actor with a
    /// cleared prefix buys nothing new, but keeps renewing.
    /// </summary>
    private static string EnsureAccountPrefix(PanelUserEntity user)
    {
        return user.AccountPrefix ?? throw new UserException(
            "برای ساخت اکانت جدید، ادمین باید برای این کاربر پیشوند اکانت تعیین کند!",
            $"The account owner has no account prefix (Docs/42): user={user.Username}");
    }

    /// <summary>
    /// The payer of an on-behalf purchase (Docs/40 D3): a dependent with a
    /// manager pays from that manager's wallet (resolved live — a missing or
    /// inactive manager is a friendly refusal); every other target pays from
    /// its own wallet. A non-admin actor always pays from its own wallet,
    /// which converges with the first row when a manager buys for its
    /// subordinate. The former «این کاربر کیف پول ندارد!» refusal is gone:
    /// every user pays from some wallet now.
    /// </summary>
    private async Task<PanelUserEntity> PayingUser(PanelUserEntity actor, PanelUserEntity owner)
    {
        if (actor.Type != PanelUserType.Admin || actor.Id == owner.Id) return actor;

        if (owner.Type == PanelUserType.Dependent && owner.Owner is int manager_id)
        {
            return await PanelUserRepo.Value.GetActiveUser(manager_id)
                   ?? throw new UserException("مدیر این کاربر در دسترس نیست؛ ابتدا مدیر را فعال یا کاربر را مستقل کنید!",
                       $"The paying manager of a dependent target is missing or inactive (Docs/40 D3): target={owner.Username}, manager-id={manager_id}");
        }

        return owner;
    }

    private async Task<InvoiceEntity> ReadQuote(int invoice_code)
    {
        var settled = await InvoiceRepo.Value.GetByCode(invoice_code);

        return settled
               ?? throw new UserException("فاکتور تسویه پیدا نشد!",
                   $"Settlement invoice not found: code={invoice_code}");
    }

    /// <summary>
    /// Username of the admin who issued an on-behalf invoice (Docs/26
    /// ActorId audit), for the History descriptions of the settlement. Null
    /// when the payer paid themself or the actor is no longer resolvable —
    /// the wallet row keeps the authoritative <c>ActorId</c> either way.
    /// </summary>
    private async Task<string?> ActorNoteOf(InvoiceEntity settled, PanelUserEntity payer)
    {
        if (settled.ActorId is not int actor_id || actor_id == payer.Id)
        {
            return null;
        }

        return (await PanelUserRepo.Value.GetActiveUser(actor_id))?.Username;
    }

    /// <summary>The Persian suffix an on-behalf History description carries; empty when the payer acted alone.</summary>
    private static string ActorSuffix(string? actor_note) => actor_note == null ? "" : $" (به درخواست {actor_note})";

    private static string TitleOf(PlanQuote quote)
    {
        var renewal = new RenewalEntity
        {
            SimultaneousUser = quote.Connections,
            TimeLimitInDays = quote.Days,
            TrafficLimit = quote.TrafficBytes,
        };

        return renewal.GetPlanTitle();
    }

    private static DateTime LaterOf(DateTime now, DateTime? current_expiry)
    {
        return current_expiry.HasValue && current_expiry.Value > now ? current_expiry.Value : now;
    }
}
