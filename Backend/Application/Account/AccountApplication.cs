using PhotonBypass.Application.Account.Model;
using PhotonBypass.Application.Model;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Account;

class AccountApplication(
    IPanelUserRepository panel_user_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    Lazy<IHistoryRepository> history_repo,
    Lazy<IWalletRepository> wallet_repo,
    Lazy<ITelegramLinkRepository> telegram_link_repo,
    Lazy<ISelfServiceGuard> self_service_guard,
    Lazy<IJobContext> job_context,
    Lazy<IPlanUsageReader> plan_usage_reader)
    : IAccountApplication
{
    /// <summary>Lifetime of a Telegram link code (D2: one-time, short-lived).</summary>
    private static readonly TimeSpan TelegramLinkLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Server page size of the admin all-records listing (Docs/48 D5).</summary>
    private const int AllHistoryPageSize = 20;

    private IPanelUserRepository PanelUserRepo { get; } = panel_user_repo;
    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;
    private Lazy<IHistoryRepository> HistoryRepo { get; } = history_repo;
    private Lazy<IWalletRepository> WalletRepo { get; } = wallet_repo;
    private Lazy<ITelegramLinkRepository> TelegramLinkRepo { get; } = telegram_link_repo;
    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;
    private Lazy<IJobContext> JobContext { get; } = job_context;
    private Lazy<IPlanUsageReader> PlanUsageReader { get; } = plan_usage_reader;

    public async Task<PanelUserEntity> GetActiveUser(string username)
    {
        var account = (await PanelUserRepo.GetUser(username)) ??
                      throw new UserException("کاربر پیدا نشد!", $"Account not found. target:{username}");

        if (account.Status == PanelUserStatus.Deactivated)
        {
            throw new UserException("کاربر غیرفعال است!", $"account is inactive: target={account.Username}");
        }

        return account;
    }

    public async Task<ApiResult<UserModel>> GetUser(string username)
    {
        var account = await GetActiveUser(username);

        var target_area = (await PanelUserRepo.GetActiveTargetArea(account.Id))
            .Select(entity => new TargetModel
            {
                Username = entity.Username,
                Fullname = entity.Fullname,
                Email = entity.Email,
                AccountPrefix = entity.AccountPrefix,
            })
            .ToDictionary(k => k.Username);

        target_area.Add(account.Username, new TargetModel
        {
                Username = account.Username,
                Fullname = account.Fullname,
                Email = account.Email,
                AccountPrefix = account.AccountPrefix,
        });

        var balance = await WalletRepo.Value.GetBalance(account.Id);
        var accounts = await LoadVpnAccounts(account.Username);

        return ApiResult<UserModel>.Success(new UserModel
        {
            Username = account.Username,
            Balance = balance,
            Email = account.Email,
            Fullname = account.Fullname,
            Picture = account.Picture,
            Type = account.Type,
            AccountPrefix = account.AccountPrefix,
            CanRenew = account.Type.AtLeast(PanelUserType.Customer),
            CanCreateAccount = account.Type.AtLeast(PanelUserType.AccountCreator) && account.AccountPrefix != null,
            IsManager = account.Type.AtLeast(PanelUserType.Manager),
            IsAdmin = account.Type == PanelUserType.Admin,
            TargetArea = target_area,
            Accounts = accounts,
        });
    }

    public async Task<ApiResult<FullUserModel>> GetFullInfo(string target)
    {
        var account = await GetActiveUser(target);

        return ApiResult<FullUserModel>.Success(new FullUserModel
        {
            Username = account.Username,
            Firstname = account.Name,
            Lastname = account.Surname,
            Email = account.Email,
            EmailValid = account.IsEmailValid,
            Mobile = account.Mobile,
            MobileValid = account.IsMobileValid,
        });
    }

    public async Task<ApiResult> EditUser(string target, EditUserModel model)
    {
        var account = await GetActiveUser(target);

        account.SetFromModel(model);

        await PanelUserRepo.Save(account);

        // IDEAS 5 D8: a management edit (actor ≠ target) is audited like
        // every other management operation; the self-service path stays
        // history-free as today. An empty actor means "no job context" (unit
        // tests) — no row either.
        var actor = JobContext.Value.Username;

        if (!string.IsNullOrEmpty(actor) && actor != target)
        {
            await HistoryRepo.Value.Save(actor, new HistoryEntity
            {
                Target = account.Id,
                Category = EventCategory.Action,
                Type = EventType.Information,
                Title = "مدیریت",
                Description = "اطلاعات پروفایل کاربر ویرایش شد.",
            });
        }

        return ApiResult.Success("ذخیره شد.");
    }

    public async Task<ApiResult> ChangePassword(string target, string token, string password)
    {
        var account = await PanelUserRepo.GetUser(target);

        return await ChangePassword(account, token, password);
    }

    public async Task<ApiResult> ChangePassword(PanelUserEntity? account, string token, string password)
    {
        if (account is not { Status: not PanelUserStatus.Deactivated } || !PasswordHasher.Verify(token, account.Password))
        {
            if (account != null)
            {
                if (account.Status != PanelUserStatus.Deactivated)
                {
                    await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
                    {
                        Target = account.Id,
                        Category = EventCategory.Security,
                        Type = EventType.Critical,
                        Title = "امنیت",
                        Description = "تلاش غیرمجاز برای تغییر کلمه عبور!",
                    });
                }

                Log.Warning("[user: {0}] Invalid password (change-pass) for {1}, status={2}",
                    account.Username, account.Username, account.Status);
            }

            throw new UserException("کلمه عبور فعلی اشتباه است!");
        }

        return await SetPassword(account, password);
    }

    public async Task<ApiResult> ChangePassword(PanelUserEntity? account, string password)
    {
        if (account is not { Status: not PanelUserStatus.Deactivated })
        {
            throw new UserException("کاربر یافت نشد یا غیرفعال است!",
                $"Cannot change password, account is null or inactive.");
        }

        return await SetPassword(account, password);
    }

    private async Task<ApiResult> SetPassword(PanelUserEntity account, string password)
    {
        // every password-setting path funnels through here (change-pass with
        // the current token, reset-pass codes, admin/manager set-password)
        AccountBusiness.ValidatePassword(password);

        account.Password = PasswordHasher.Hash(password);

        await PanelUserRepo.Save(account);

        await HistoryRepo.Value.Save(JobContext.Value.Username, new HistoryEntity
        {
            Target = account.Id,
            Category = EventCategory.Security,
            Type = EventType.Success,
            Title = "امنیت",
            Description = "تغییر کلمه عبور اکانت.",
        });

        return ApiResult.Success("کلمه عبور تغییر کرد.");
    }

    public async Task<ApiResult<IList<HistoryModel>>> GetHistory(string target, DateTime? from, DateTime? to)
    {
        var owner = await GetActiveUser(target);

        var records = await HistoryRepo.Value.GetHistory(owner.Id, from, to);
        var issuer_ids = records.Select(h => h.Issuer ?? 0).Where(id => id > 0);
        var issuers = await PanelUserRepo.GetUsernamesByUserId(issuer_ids);

        var result = records.Select(history => new HistoryModel
        {
            Category = history.Category,
            Type = history.Type,
            Description = history.Description,
            EventTime = history.Created,
            EventTimeTitle = history.Created.ToPersianString(),
            Id = history.Id,
            Issuer = history.Issuer.HasValue && issuers.TryGetValue(history.Issuer.Value, out var issuer)
                ? issuer
                : null,
            Target = target,
            Title = history.Title,
            Value = history.Value,
            Price = history.Price,
        });

        return ApiResult<IList<HistoryModel>>.Success([.. result]);
    }

    public async Task<ApiResult<PagedResult<HistoryModel>>> GetAllHistory(int page, DateTime? from, DateTime? to, string? search)
    {
        if (page < 1)
        {
            throw new UserException("شماره صفحه نامعتبر است!", $"Invalid all-history page: {page}");
        }

        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (!actor.Type.AtLeast(PanelUserType.Admin))
        {
            throw new UserException("مشاهده‌ی همه رکوردها فقط برای ادمین مجاز است!",
                $"All-records history is admin-only (Docs/48 D2): actor={actor.Username}, type={actor.Type}", 403);
        }

        var (records, total) = await HistoryRepo.Value.GetAllHistory(from, to, search, page, AllHistoryPageSize);

        // one batch resolves both the per-row target and the issuer names —
        // deactivated users included (no status filter on the lookup)
        var usernames = await PanelUserRepo.GetUsernamesByUserId(
            records.Select(h => h.Target)
                .Concat(records.Where(h => h.Issuer.HasValue).Select(h => h.Issuer!.Value)));

        var result = records.Select(history => new HistoryModel
        {
            Category = history.Category,
            Type = history.Type,
            Description = history.Description,
            EventTime = history.Created,
            EventTimeTitle = history.Created.ToPersianString(),
            Id = history.Id,
            Issuer = history.Issuer.HasValue && usernames.TryGetValue(history.Issuer.Value, out var issuer)
                ? issuer
                : null,
            // Target is FK-guaranteed to resolve; Issuer is nullable by design
            Target = usernames[history.Target],
            Title = history.Title,
            Value = history.Value,
            Price = history.Price,
        });

        return ApiResult<PagedResult<HistoryModel>>.Success(new PagedResult<HistoryModel>
        {
            Page = page,
            PageSize = AllHistoryPageSize,
            TotalCount = total,
            Items = [.. result],
        });
    }

    public async Task<ApiResult<TelegramLinkModel>> CreateTelegramLink(string target)
    {
        var account = await GetActiveUser(target);

        if (account.TelegramChatId != null)
        {
            var connected = ApiResult<TelegramLinkModel>.Success(new TelegramLinkModel { Connected = true });

            connected.Message = "این حساب قبلاً به تلگرام متصل است.";

            return connected;
        }

        // retire the pending codes so only the newest deep link can bind
        await TelegramLinkRepo.Value.ExpireActiveCodes(account.Id);

        var code = HashHandler.GenerateUrlSafeCode();

        await TelegramLinkRepo.Value.AddCode(new TelegramLinkEntity
        {
            UserId = account.Id,
            Code = code,
            ExpireDate = DateTime.Now + TelegramLinkLifetime,
        });

        Log.Information("[user: {0}] Telegram link code issued: user-id={1}",
            JobContext.Value.Username, account.Id);

        return ApiResult<TelegramLinkModel>.Success(new TelegramLinkModel { Connected = false, Code = code });
    }

    public async Task<ApiResult<TelegramLinkModel>> GetTelegramLinkStatus(string target)
    {
        var account = await GetActiveUser(target);

        return ApiResult<TelegramLinkModel>.Success(new TelegramLinkModel
        {
            Connected = account.TelegramChatId != null,
        });
    }

    public async Task<ApiResult> DisconnectTelegram(string target)
    {
        var account = await GetActiveUser(target);

        if (account.TelegramChatId != null)
        {
            await PanelUserRepo.SetTelegramChat(account.Id, null);

            Log.Information("[user: {0}] Telegram chat detached: user-id={1}",
                JobContext.Value.Username, account.Id);
        }

        return ApiResult.Success("اتصال تلگرام قطع شد.");
    }

    /// <summary>
    /// Every VPN account of the user, any status (Docs/31 D1): one overview
    /// read behind the shared mapper — Deactivated rows stay listed so the
    /// switcher can offer a revival renewal.
    /// </summary>
    private async Task<IList<UserVpnAccountModel>> LoadVpnAccounts(string panel_username)
    {
        var rows = await VpnAccountRepo.Value.GetAccountsOverview([panel_username]);
        await PlanUsageOverlay.Apply(rows, PlanUsageReader.Value);

        return rows.Select(UserVpnAccountModel.Of).ToList();
    }
}
