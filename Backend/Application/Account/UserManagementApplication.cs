using PhotonBypass.Application.Account.Model;
using PhotonBypass.Application.Model;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Servers;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Account;

class UserManagementApplication(
    IPanelUserRepository panel_user_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IRealmRepository> realm_repo,
    Lazy<IPlanStateRepository> plan_state_repo,
    Lazy<IAccountApplication> account_app,
    Lazy<IHistoryRepository> history_repo,
    Lazy<IWalletRepository> wallet_repo,
    Lazy<ISelfServiceGuard> self_service_guard,
    Lazy<IAccessService> access,
    Lazy<IAccountRadiusSyncService> account_radius_srv,
    Lazy<IJobContext> job_context,
    IUserGroupAssignment group_assignment,
    Lazy<IPlanUsageReader> plan_usage_reader) : IUserManagementApplication
{
    private const int ListPageSize = 20;

    private const string ManagementHistoryTitle = "مدیریت";

    private IPanelUserRepository PanelUserRepo { get; } = panel_user_repo;

    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;

    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;

    private Lazy<IRealmRepository> RealmRepo { get; } = realm_repo;

    private Lazy<IPlanStateRepository> PlanStateRepo { get; } = plan_state_repo;

    private Lazy<IAccountApplication> AccountApp { get; } = account_app;

    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;

    private Lazy<IWalletRepository> WalletRepo { get; } = wallet_repo;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    private Lazy<IAccessService> Access { get; } = access;

    private Lazy<IAccountRadiusSyncService> AccountRadiusSrv { get; } = account_radius_srv;

    private Lazy<IJobContext> JobContext { get; } = job_context;
    private Lazy<IPlanUsageReader> PlanUsageReader { get; } = plan_usage_reader;

    private IUserGroupAssignment GroupAssignment { get; } = group_assignment;

    public async Task<ApiResult<PagedResult<UserRowModel>>> GetList(string? search, int page)
    {
        if (page < 1)
        {
            throw new UserException("شماره صفحه نامعتبر است!", $"Invalid user list page: {page}");
        }

        var actor = await ResolveActor();

        if (!actor.Type.AtLeast(PanelUserType.Manager))
        {
            throw Forbidden("مشاهده لیست کاربران مجاز نیست!", actor);
        }

        // manager → own subordinates (inactive included); admin → everyone
        int? owner_id = actor.Type == PanelUserType.Admin ? null : actor.Id;

        var (rows, total) = await PanelUserRepo.SearchUsers(owner_id, search, page, ListPageSize);

        // Docs/22 §3.6: the VPN accounts nest under their user rows — one
        // paged query, never per-row
        var accounts = await VpnAccountRepo.Value.GetAccountsOverview(rows.Select(row => row.Username));
        await PlanUsageOverlay.Apply(accounts, PlanUsageReader.Value);

        // IDEAS 5 D2: balances are admin-only (Docs/20 §3 — a manager never
        // sees a wallet); one grouped read for the page, never per-row, and
        // through the counted-row rule (Docs/15 note 4) like the receipts queue
        var balances = actor.Type == PanelUserType.Admin
            ? await WalletRepo.Value.GetBalances(rows.Select(row => row.Id))
            : null;

        var items = rows.Select(row => new UserRowModel
        {
            Username = row.Username,
            Name = row.Name,
            Surname = row.Surname,
            Email = row.Email,
            Mobile = row.Mobile,
            IsEmailValid = row.IsEmailValid,
            IsMobileValid = row.IsMobileValid,
            Type = row.Type,
            AccountPrefix = row.AccountPrefix,
            CanRenew = row.Type.AtLeast(PanelUserType.Customer),
            CanCreateAccount = row.Type.AtLeast(PanelUserType.AccountCreator) && row.AccountPrefix != null,
            Status = row.Status,
            Owner = row.Owner,
            GroupId = actor.Type == PanelUserType.Admin ? row.GroupId : null,
            GroupTitle = actor.Type == PanelUserType.Admin ? row.GroupTitle : null,
            /// Docs/51 §4: the personal threshold override rides the row for
            /// the admin's edit modal; the effective floor stays server-side
            PersonalThreshold = actor.Type == PanelUserType.Admin ? row.PersonalThreshold : null,
            Balance = balances?.GetValueOrDefault(row.Id),
            Created = row.Created,
            CreatedTitle = row.Created.ToPersianString(),
            Accounts = accounts.Where(account => account.Owner == row.Username)
                .Select(account =>
                {
                    // Docs/39 D8: a pending first-auth plan shows «شروع نشده» and
                    // keeps its time axis out of the exhaustion derivation
                    var activation_pending = PlanStateBusiness.IsActivationPending(account.HasPlan, account.FirstAuth, account.ActivationDate);

                    return new UserAccountRowModel
                    {
                        Id = account.AccountId,
                        Username = account.Username,
                        RealmId = account.RealmId,
                        RealmName = account.RealmName,
                        Status = account.Status,
                        Created = account.Created,
                        HasPlan = account.HasPlan,
                        ActivationPending = activation_pending,
                        PlanExhausted = PlanStateBusiness.IsExhausted(account.HasPlan, account.ExpirationDate, account.TrafficLeft, activation_pending),
                        SimultaneousUser = account.SimultaneousUser,
                        ExpirationDate = account.ExpirationDate,
                        TrafficLimit = account.TrafficLimit,
                        TrafficLeft = account.TrafficLeft,
                        TrafficUsed = account.TrafficUsed,
                        TimeLimitInDays = account.TimeLimitInDays,
                        RateLimitInMeg = account.RateLimitInMeg,
                        RateLimitBurstInMeg = account.RateLimitBurstInMeg,
                        LastConnectTime = account.LastConnectTime,
                    };
                })
                .ToList(),
        });

        return ApiResult<PagedResult<UserRowModel>>.Success(new PagedResult<UserRowModel>
        {
            Page = page,
            PageSize = ListPageSize,
            TotalCount = total,
            Items = [.. items],
        });
    }

    public async Task<ApiResult> Create(CreateUserModel model)
    {
        // same policy as self-service registration (Docs/20 D12: the creator
        // sets the initial password — it must satisfy the portal policy)
        AccountBusiness.ValidatePassword(model.Password);

        var actor = await ResolveActor();

        var account = AccountBusiness.CreateFromModel(model);
        var duplicated = await PanelUserRepo.CheckUniqueData(account.Username, account.Email, account.Mobile);

        // same contract as the unique-index catch in PanelUserRepository.Save
        // (Docs/20 step 17), with friendlier per-field messages
        if ((duplicated & 1) == 1)
        {
            throw new UserException("این نام کاربری قبلا استفاده شده است!", $"Duplicate username: {account.Username}", 409);
        }

        if ((duplicated & 2) == 2)
        {
            throw new UserException("این ایمیل قبلا استفاده شده است!", $"Duplicate email: {account.Email}", 409);
        }

        if ((duplicated & 4) == 4)
        {
            throw new UserException("این  شماره همراه قبلا استفاده شده است!", $"Duplicate mobile: {account.Mobile}", 409);
        }

        if (actor.Type == PanelUserType.Manager)
        {
            // Docs/20 §3 + Docs/40: a manager always creates its own
            // dependent — no type or owner choice
            if (model.Type != null || !string.IsNullOrWhiteSpace(model.Owner))
            {
                throw new UserException("تعیین نوع یا مالک فقط برای ادمین مجاز است!",
                    $"Manager tried to create with type/owner: type={model.Type}, owner={model.Owner}, actor={actor.Username}");
            }

            account.Owner = actor.Id;
            account.Type = PanelUserType.Dependent;
        }
        else
        {
            if (model.Type == PanelUserType.Admin)
            {
                throw new UserException("ساخت حساب ادمین مجاز نیست!",
                    "Admin creation is refused (Docs/20 D9: exactly one admin, no promotion path).");
            }

            if (!string.IsNullOrWhiteSpace(model.Owner))
            {
                // Docs/40 D2: an owned user is always a dependent. An explicit
                // non-Dependent choice is refused; the default follows the owner.
                if (model.Type is { } requested && requested != PanelUserType.Dependent)
                {
                    throw new UserException("کاربرِ دارای مدیر باید «وابسته» باشد!",
                        $"A created user with an owner must be a Dependent (Docs/40 D2): type={requested}, owner={model.Owner}");
                }

                account.Type = PanelUserType.Dependent;
                account.Owner = (await ResolveManagerOwner(model.Owner, exclude: null)).Id;
            }
            else
            {
                account.Type = model.Type ?? PanelUserType.Customer;
            }
        }

        // Docs/42 D3: the default namespace root is the panel username —
        // the admin may change or clear it later (set-prefix)
        account.AccountPrefix = account.Username;

        // Docs/22 D9: a panel user is created bare — its VPN account (and
        // credentials) arrive with the first purchase
        account.Password = PasswordHasher.Hash(model.Password);
        await GroupAssignment.AssignOnCreate(account, actor, model.GroupId);

        await PanelUserRepo.Save(account);

        await SaveHistory(account.Id, "کاربر جدید ساخته شد.");

        // IDEAS 5 D9: the `?target=` endpoints (full-info, edit-user,
        // telegram-link) check the actor's cached target area, which was
        // filled at login — drop it so the new subordinate is reachable in
        // this session (the /api/user/* endpoints check the relationship live)
        Access.Value.InvalidateTargetArea(actor.Username);

        Log.Information("User created by {0}: username={1}, owner={2}, type={3}",
            actor.Username, account.Username, account.Owner, account.Type);

        return ApiResult.Success("کاربر ساخته شد.");
    }

    public async Task<ApiResult> SetPassword(string target, string password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new UserException("کلمه عبور خالی است!");
        }

        var actor = await ResolveActor();
        var account = await GetTarget(target);

        if (actor.Type == PanelUserType.Admin)
        {
            EnsureNotSelf(actor, account, "تغییر کلمه عبور خود از این مسیر مجاز نیست!");
        }
        else if (actor.Type == PanelUserType.Manager)
        {
            EnsureSubordinate(actor, account);
        }
        else
        {
            throw Forbidden("بازنشانی کلمه عبور مجاز نیست!", actor);
        }

        return await AccountApp.Value.ChangePassword(account, password);
    }

    /// <summary>
    /// Docs/40: sets the target's ladder value — the one endpoint that
    /// replaces set-role + set-self-service. Admin: anyone but itself and
    /// never to Admin (D9). Manager: promoting its own dependents to
    /// Customer or AccountCreator only — the promotion clears the Owner
    /// atomically («مستقل کردن»), because the ownership rule (D2) leaves no
    /// owned non-dependent. Demotion to Dependent is admin-only and keeps
    /// or clears the Owner as delivered (an ownerless dependent is legal).
    /// </summary>
    public async Task<ApiResult> SetType(string target, PanelUserType type)
    {
        var actor = await ResolveActor();

        if (!Enum.IsDefined(type))
        {
            throw new UserException("این نوع کاربر قابل اعمال نیست!",
                $"Undefined panel-user type (Docs/40): {type}");
        }

        var account = await GetTarget(target);

        if (actor.Type == PanelUserType.Admin)
        {
            EnsureNotSelf(actor, account, "تغییر نوع خود مجاز نیست!");
            EnsureNotAdmin(account, "نوع حساب ادمین قابل تغییر نیست!");

            if (type == PanelUserType.Admin)
            {
                throw new UserException("این نوع قابل اعمال نیست!",
                    "Admin has no promotion path (Docs/20 D9: exactly one admin).");
            }

            // the old demotion guard: a manager with active subordinates
            // keeps its type until the subordinates are gone
            if (account.Type == PanelUserType.Manager && type < PanelUserType.Manager &&
                await PanelUserRepo.HasActiveSubordinate(account.Id))
            {
                throw new UserException("این مدیر زیر دست فعال دارد؛ ابتدا آنها را جدا یا غیرفعال کنید!",
                    $"Cannot demote a manager with active subordinates (Docs/20 §3): target={account.Username}");
            }
        }
        else if (actor.Type == PanelUserType.Manager)
        {
            EnsureSubordinate(actor, account);

            if (type is not (PanelUserType.Customer or PanelUserType.AccountCreator))
            {
                throw new UserException("مدیر فقط می‌تواند زیر دست خود را «مشتری» یا «اکانت‌ساز» کند!",
                    $"A manager promotes its own dependents to Customer/AccountCreator only (Docs/40): target={account.Username}, requested={type}");
            }
        }
        else
        {
            throw Forbidden("تغییر نوع کاربر مجاز نیست!", actor);
        }

        var was_owned = account.Owner;

        account.Type = type;

        // Docs/40 D2 (the ownership rule): no owned non-dependent exists —
        // every promotion to Customer or above detaches from the manager
        if (type != PanelUserType.Dependent)
        {
            account.Owner = null;
        }

        await PanelUserRepo.Save(account);

        // both target areas changed shape: the promoted user itself and the
        // manager it was detached from
        Access.Value.InvalidateTargetArea(account.Username);

        if (was_owned.HasValue)
        {
            await InvalidateOwner(was_owned.Value);
        }

        var note = type == PanelUserType.Dependent || was_owned == null
            ? string.Empty
            : " و از مدیر خود جدا شد";

        await SaveHistory(account.Id, $"نوع کاربر به «{PersianType(type)}» تغییر کرد{note}.");

        Log.Information("User type changed by {0}: target={1}, type={2}, owner={3} -> {4}",
            actor.Username, account.Username, type, was_owned, account.Owner);

        return ApiResult.Success("نوع کاربر تغییر کرد.");
    }

    public async Task<ApiResult> SetOwner(string target, string? owner)
    {
        var actor = await RequireAdmin();

        var account = await GetTarget(target);

        EnsureNotSelf(actor, account, "تغییر مالک خود مجاز نیست!");
        EnsureNotAdmin(account, "حساب ادمین زیر دست هیچ‌کس نیست!");

        // Docs/40 D2: only a dependent carries an owner — attach or detach is
        // a Dependent-target operation; promoting a user off the ladder's
        // bottom happens through set-type instead
        if (account.Type != PanelUserType.Dependent)
        {
            throw new UserException("فقط کاربر «وابسته» می‌تواند مدیر داشته باشد!",
                $"set-owner accepts a Dependent target only (Docs/40 D2): target={account.Username}, type={account.Type}");
        }

        var old_owner_id = account.Owner;
        var new_owner = string.IsNullOrWhiteSpace(owner) ? null : await ResolveManagerOwner(owner, exclude: account);

        account.Owner = new_owner?.Id;

        await PanelUserRepo.Save(account);

        // both target areas changed shape: the detached and the attached manager
        if (old_owner_id.HasValue)
        {
            await InvalidateOwner(old_owner_id.Value);
        }

        if (new_owner != null)
        {
            Access.Value.InvalidateTargetArea(new_owner.Username);
        }

        await SaveHistory(account.Id, new_owner == null
            ? "از زیر دست جدا شد."
            : $"زیر دست «{new_owner.Username}» شد.");

        Log.Information("Owner changed by {0}: target={1}, owner={2}", actor.Username, account.Username, new_owner?.Username);

        return ApiResult.Success(new_owner == null ? "کاربر از زیر دست جدا شد." : "کاربر به مدیر جدید منتقل شد.");
    }

    public async Task<ApiResult> SetPrefix(string target, string? prefix)
    {
        // Docs/42: admin-only — a manager asks the admin for its dependents
        // (the default prefix of a created dependent keeps the funnel open)
        var actor = await RequireAdmin();

        var account = await GetTarget(target);

        EnsureNotSelf(actor, account, "تغییر پیشوند اکانت خود مجاز نیست!");
        EnsureNotAdmin(account, "حساب ادمین پیشوند اکانت ندارد!");

        var new_prefix = string.IsNullOrWhiteSpace(prefix) ? null : prefix.Trim();

        if (new_prefix != null)
        {
            AccountBusiness.ValidateAccountPrefix(new_prefix);

            if (await PanelUserRepo.IsPrefixTaken(new_prefix, account.Id))
            {
                throw new UserException("این پیشوند اکانت قبلا استفاده شده است!",
                    $"Account prefix already taken (Docs/42): prefix={new_prefix}, target={account.Username}", 409);
            }
        }

        var was_prefix = account.AccountPrefix;

        account.AccountPrefix = new_prefix;

        await PanelUserRepo.Save(account);

        await SaveHistory(account.Id, new_prefix switch
        {
            null => "پیشوند اکانت حذف شد؛ ساخت اکانت جدید برای این کاربر مسدود می‌شود.",
            _ => was_prefix == null
                ? $"پیشوند اکانت «{new_prefix}» تنظیم شد."
                : $"پیشوند اکانت به «{new_prefix}» تغییر کرد.",
        });

        Log.Information("Account prefix changed by {0}: target={1}, prefix={2} -> {3}",
            actor.Username, account.Username, was_prefix ?? "<none>", new_prefix ?? "<cleared>");

        return ApiResult.Success(new_prefix == null
            ? "پیشوند اکانت حذف شد؛ ساخت اکانت جدید برای این کاربر مسدود شد."
            : "پیشوند اکانت تغییر کرد.");
    }
    /// <summary>
    /// Sets the payer's personal threshold override (Docs/51 §4, Docs/56 D5):
    /// a set value wins over the group floor, a cleared one falls back to it.
    /// Admin-only; the value is ≤ 0 like every floor (a negative allowance).
    /// The change never triggers an immediate sweep — the hourly blocking
    /// sweep applies it (Docs/52 §6).
    /// </summary>
    public async Task<ApiResult> SetPersonalThreshold(string target, int? threshold)
    {
        var actor = await RequireAdmin();

        var account = await GetTarget(target);

        EnsureNotAdmin(account, "حساب ادمین آستانه شخصی ندارد!");

        if (threshold is > 0)
        {
            throw new UserException("آستانه شخصی باید صفر یا عددی منفی باشد!",
                $"A personal threshold is a debt allowance, never positive (Docs/51 4): target={target}, value={threshold}");
        }

        var was_threshold = account.PersonalThreshold;

        account.PersonalThreshold = threshold;

        await PanelUserRepo.Save(account);

        await SaveHistory(account.Id, threshold switch
        {
            null => "آستانه شخصی حذف شد؛ آستانه گروه اعمال می‌شود.",
            _ => was_threshold == threshold
                ? $"آستانه شخصی «{threshold.Value:N0}» تومان تمدید شد."
                : $"آستانه شخصی به «{threshold.Value:N0}» تومان تغییر کرد.",
        });

        Log.Information("Personal threshold changed by {0}: target={1}, {2} -> {3}",
            actor.Username, account.Username, was_threshold?.ToString() ?? "<group>", threshold?.ToString() ?? "<cleared>");

        return ApiResult.Success("آستانه شخصی کاربر تغییر کرد؛ در جاروی بعدی اعمال می‌شود.");
    }

    public async Task<ApiResult> SetGroup(string target, int group_id)
    {
        var actor = await RequireAdmin();
        var account = await GetTarget(target);

        EnsureNotAdmin(account, "حساب ادمین گروه کاربری ندارد!");

        var group = await GroupAssignment.RequireGroup(group_id);

        account.GroupId = group.Id;

        await PanelUserRepo.Save(account);

        await SaveHistory(account.Id, $"گروه کاربری به «{group.Title}» تغییر کرد.");

        Log.Information("User group changed by {0}: target={1}, group={2}", actor.Username, account.Username, group.Code);

        return ApiResult.Success("گروه کاربر تغییر کرد.");
    }

    public async Task<ApiResult> SetStatus(string target, PanelUserStatus status)
    {
        var actor = await ResolveActor();
        var account = await GetTarget(target);

        EnsureNotSelf(actor, account, "تغییر وضعیت خود از این مسیر مجاز نیست!");

        if (actor.Type == PanelUserType.Admin)
        {
            // the admin may change anyone's status but itself — D9/D13
        }
        else if (actor.Type == PanelUserType.Manager)
        {
            EnsureSubordinate(actor, account);
        }
        else
        {
            throw Forbidden("تغییر وضعیت کاربر مجاز نیست!", actor);
        }

        if (!Enum.IsDefined(status))
        {
            throw new UserException("این وضعیت قابل اعمال نیست!",
                $"Undefined panel-user status (Docs/22 D12): {status}");
        }

        if (account.Status == status)
        {
            return ApiResult.Success("وضعیت کاربر تغییر نکرد.");
        }

        var was_deactivated = account.Status == PanelUserStatus.Deactivated;

        account.Status = status;

        await PanelUserRepo.Save(account);

        // Docs/22 D12: panel deactivation carries the VPN accounts with it
        // (old whole-account semantics), but a manager-suspended or a
        // debt-blocked account keeps its own state across both directions
        // (Docs/20 D13, Docs/15 review phase): only Active → Deactivated on
        // the way out, only Deactivated → Active on the way back, and never
        // back for an account that still has a rejected purchase
        List<VpnAccountEntity> changed;

        if (status == PanelUserStatus.Deactivated)
        {
            changed = (await VpnAccountRepo.Value.GetByUser(account.Id))
                .Where(vpn_account => vpn_account.Status == VpnAccountStatus.Active)
                .ToList();

            await VpnAccountRepo.Value.SetStatusFrom(changed.Select(vpn_account => vpn_account.Id),
                VpnAccountStatus.Active, VpnAccountStatus.Deactivated);
        }
        else if (was_deactivated)
        {
            var vpn_accounts = (await VpnAccountRepo.Value.GetByUser(account.Id))
                .Where(vpn_account => vpn_account.Status == VpnAccountStatus.Deactivated)
                .ToList();

            var debt_blocked = await RenewalRepo.Value.GetAccountIdsWithRejectedPurchase(vpn_accounts.Select(vpn_account => vpn_account.Id));

            changed = vpn_accounts.Where(vpn_account => !debt_blocked.Contains(vpn_account.Id)).ToList();

            await VpnAccountRepo.Value.SetStatusFrom(changed.Select(vpn_account => vpn_account.Id),
                VpnAccountStatus.Deactivated, VpnAccountStatus.Active);
        }
        else
        {
            changed = [];
        }

        // the cached target area only depends on the Deactivated flag — drop
        // it on transitions crossing that boundary so access rules apply now
        if (was_deactivated || status == PanelUserStatus.Deactivated)
        {
            Access.Value.InvalidateTargetArea(account.Username);
        }

        await SaveHistory(account.Id, PersianStatusHistory(status));

        Log.Information("Panel-user status changed by {0}: target={1}, status={2}, vpn-accounts-changed={3}",
            actor.Username, account.Username, status, changed.Count);

        // best-effort immediate VPN sync of the accounts this call changed
        // only: adapters skip clients already in the desired state, and the
        // hourly sweep reconciles any failure — closing live sessions is the
        // radius server's own job (D-D)
        await SyncAccountStatuses(account, changed, status == PanelUserStatus.Active);

        return ApiResult.Success(PersianStatusMessage(status));
    }

    public async Task<ApiResult> SetAccountStatus(int account_id, VpnAccountStatus status)
    {
        var actor = await RequireManager();

        if (!Enum.IsDefined(status))
        {
            throw new UserException("این وضعیت قابل اعمال نیست!",
                $"Undefined VPN-account status (Docs/22 D12): {status}");
        }

        var account = await VpnAccountRepo.Value.GetAccount(account_id)
                      ?? throw new UserException("اکانت VPN پیدا نشد!", $"VPN account not found: id={account_id}");

        if (actor.Type != PanelUserType.Admin)
        {
            var owner = await PanelUserRepo.GetActiveUser(account.UserId);

            if (owner is not { Owner: int owner_id } || owner_id != actor.Id)
            {
                throw Forbidden("این اکانت VPN متعلق به زیرمجموعهی شما نیست!", actor);
            }
        }

        // Docs/15 review phase (D4): Blocked is system-only — the debt
        // cascade alone sets it, and an account with a rejected purchase is
        // unblocked by settling the debt, never by hand
        if (status == VpnAccountStatus.Blocked)
        {
            throw new UserException("این وضعیت فقط از طریق تسویه بدهی تغییر می‌کند!",
                $"Blocked is a system-only VPN-account status (Docs/15 D4): account-id={account.Id}");
        }

        if (status == VpnAccountStatus.Active &&
            (await RenewalRepo.Value.GetAccountIdsWithRejectedPurchase([account.Id])).Contains(account.Id))
        {
            throw new UserException("این اکانت به علت بدهی مسدود است؛ ابتدا بدهی را تسویه کنید!",
                $"A debt-blocked VPN account is activated by settling the wallet debt only (Docs/15 D4): account-id={account.Id}");
        }

        if (account.Status == status)
        {
            return ApiResult.Success("وضعیت اکانت تغییر نکرد.");
        }

        account.Status = status;

        await VpnAccountRepo.Value.Save(account);

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = account.UserId,
            VpnAccountId = account.Id,
            Category = EventCategory.Action,
            Type = EventType.Information,
            Title = ManagementHistoryTitle,
            Description = PersianAccountStatusHistory(status),
        });

        Log.Information("VPN-account status changed by {0}: account-id={1}, username={2}, status={3}",
            actor.Username, account.Id, account.Username, status);

        // best-effort immediate VPN sync; the hourly sweep reconciles (D-D)
        try
        {
            if (status == VpnAccountStatus.Active)
            {
                await AccountRadiusSrv.Value.ActivateUsers([account.Username]);
            }
            else
            {
                await AccountRadiusSrv.Value.DeactivateUsers([account.Username]);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[set-account-status] Immediate radius sync failed; the hourly sweep will reconcile: account-id={0}, status={1}",
                account.Id, status);
        }

        return ApiResult.Success(PersianAccountStatusMessage(status));
    }

    private async Task SyncAccountStatuses(PanelUserEntity account, List<VpnAccountEntity> vpn_accounts, bool activate)
    {
        if (vpn_accounts.Count == 0)
        {
            return;
        }

        try
        {
            var usernames = vpn_accounts.Select(vpn_account => vpn_account.Username).ToList();

            if (activate)
            {
                await AccountRadiusSrv.Value.ActivateUsers(usernames);
            }
            else
            {
                await AccountRadiusSrv.Value.DeactivateUsers(usernames);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[set-status] Immediate radius sync failed; the hourly sweep will reconcile: target={0}",
                account.Username);
        }
    }

    private async Task<PanelUserEntity> ResolveActor()
    {
        return await SelfServiceGuard.Value.ResolveActor();
    }

    private async Task<PanelUserEntity> RequireAdmin()
    {
        var actor = await ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw Forbidden("این عملیات فقط برای ادمین مجاز است!", actor);
        }

        return actor;
    }

    private async Task<PanelUserEntity> RequireManager()
    {
        var actor = await ResolveActor();

        if (!actor.Type.AtLeast(PanelUserType.Manager))
        {
            throw Forbidden("این عملیات فقط برای مدیر و ادمین مجاز است!", actor);
        }

        return actor;
    }

    private async Task<PanelUserEntity> GetTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new UserException("کاربر هدف مشخص نشده!", "Management endpoints require a target username.");
        }

        return await PanelUserRepo.GetUser(target)
               ?? throw new UserException("کاربر پیدا نشد!", $"Account not found. target:{target}");
    }

    /// <summary>
    /// The attach target of <c>set-owner</c>/<c>create</c>: an active manager
    /// (Docs/20 §3 — subordinates hang off managers), never the account being
    /// attached and never through an ownership cycle.
    /// </summary>
    private async Task<PanelUserEntity> ResolveManagerOwner(string owner_username, PanelUserEntity? exclude)
    {
        var owner = await PanelUserRepo.GetUser(owner_username)
                    ?? throw new UserException("مدیر جدید پیدا نشد!", $"Owner account not found: {owner_username}");

        if (owner.Status == PanelUserStatus.Deactivated || owner.Type != PanelUserType.Manager)
        {
            throw new UserException("مالک جدید باید یک مدیر فعال باشد!",
                $"Owner must be an active manager (Docs/20 §3): {owner_username}, type={owner.Type}, status={owner.Status}");
        }

        if (exclude != null)
        {
            if (owner.Id == exclude.Id)
            {
                throw new UserException("کاربر نمی‌تواند زیر دست خودش باشد!",
                    $"Self-ownership refused: {owner_username}");
            }

            // walk the owner chain upwards: attaching under a descendant would
            // create a cycle (A→B→…→A)
            var current = owner;

            while (current.Owner.HasValue)
            {
                if (current.Owner.Value == exclude.Id)
                {
                    throw new UserException("این انتقال یک چرخه می‌سازد!",
                        $"Ownership cycle refused: {owner_username} is already under {exclude.Username}");
                }

                var next = await PanelUserRepo.GetActiveUser(current.Owner.Value);

                if (next == null)
                {
                    break;
                }

                current = next;
            }
        }

        return owner;
    }

    private static void EnsureNotSelf(PanelUserEntity actor, PanelUserEntity account, string message)
    {
        if (actor.Id == account.Id)
        {
            throw new UserException(message,
                $"Self-operation refused (Docs/20 D9): actor={actor.Username}", 403);
        }
    }

    private static void EnsureNotAdmin(PanelUserEntity account, string message)
    {
        if (account.Type == PanelUserType.Admin)
        {
            throw new UserException(message,
                $"The single admin account is out of scope for management operations (Docs/20 D9): {account.Username}");
        }
    }

    private static void EnsureSubordinate(PanelUserEntity actor, PanelUserEntity account)
    {
        if (account.Owner != actor.Id)
        {
            throw Forbidden("این کاربر زیر دست شما نیست!", actor);
        }
    }

    private static UserException Forbidden(string message, PanelUserEntity actor)
    {
        return new UserException(message,
            $"Management operation refused (Docs/20 §3): actor={actor.Username}, type={actor.Type}", 403);
    }

    private static string PersianType(PanelUserType type)
    {
        return type switch
        {
            PanelUserType.Dependent => "وابسته",
            PanelUserType.Customer => "مشتری",
            PanelUserType.AccountCreator => "اکانت‌ساز",
            PanelUserType.Manager => "مدیر",
            _ => "ادمین",
        };
    }

    private static string PersianStatusHistory(PanelUserStatus status)
    {
        return status switch
        {
            PanelUserStatus.Active => "حساب کاربر فعال شد.",
            _ => "حساب کاربر غیرفعال شد.",
        };
    }

    private static string PersianStatusMessage(PanelUserStatus status)
    {
        return status switch
        {
            PanelUserStatus.Active => "حساب کاربر فعال شد.",
            _ => "حساب کاربر غیرفعال شد.",
        };
    }

    private static string PersianAccountStatusHistory(VpnAccountStatus status)
    {
        return status switch
        {
            VpnAccountStatus.Active => "اکانت VPN فعال شد.",
            VpnAccountStatus.Suspended => "سرویس VPN اکانت غیرفعال شد.",
            VpnAccountStatus.Blocked => "اکانت VPN به علت بدهی مسدود است.",
            _ => "اکانت VPN غیرفعال شد.",
        };
    }

    private static string PersianAccountStatusMessage(VpnAccountStatus status)
    {
        return status switch
        {
            VpnAccountStatus.Active => "اکانت VPN فعال شد.",
            VpnAccountStatus.Suspended => "سرویس VPN اکانت غیرفعال شد.",
            VpnAccountStatus.Blocked => "اکانت VPN به علت بدهی مسدود است.",
            _ => "اکانت VPN غیرفعال شد.",
        };
    }

    private async Task InvalidateOwner(int owner_id)
    {
        var owner = await PanelUserRepo.GetActiveUser(owner_id);

        if (owner != null)
        {
            Access.Value.InvalidateTargetArea(owner.Username);
        }
    }

    private Task SaveHistory(int target_id, string description)
    {
        return HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = target_id,
            Category = EventCategory.Action,
            Type = EventType.Information,
            Title = ManagementHistoryTitle,
            Description = description,
        });
    }
}
