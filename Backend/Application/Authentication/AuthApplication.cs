using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Account.Model;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.OutSource.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Authentication;

class AuthApplication(
    IPanelUserRepository panel_user_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    IHistoryRepository history_repo,
    Lazy<IResetPassRepository> reset_pass_repo,
    ISocialMediaService social_media_srv,
    Lazy<IAccountApplication> account_app,
    Lazy<IEmailService> email_srv,
    IMemoryCache reset_limit_cache,
    IOptions<ManagementOptions> options,
    IOptions<SocialMediaOptions> social_options,
    IUserGroupAssignment group_assignment,
    Lazy<IPlanUsageReader> plan_usage_reader)
    : IAuthApplication
{
    /// <summary>Reset-code requests allowed per identifier inside the window.</summary>
    private const int MaxResetRequestsPerWindow = 3;

    /// <summary>
    /// The single answer every rejected login gets — an unknown user, a wrong
    /// password and a deactivated account are indistinguishable to the caller.
    /// </summary>
    private const string RejectedLoginMessage = "نام کاربری یا کلمه عبور اشتباه است!";

    private static readonly TimeSpan ResetRateWindowLength = TimeSpan.FromHours(1);

    private static readonly object ResetRateLimitLock = new();

    private IPanelUserRepository PanelUserRepo { get; } = panel_user_repo;
    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;
    private IHistoryRepository HistoryRepo { get; } = history_repo;
    private Lazy<IResetPassRepository> ResetPassRepo { get; } = reset_pass_repo;
    private ISocialMediaService SocialMediaSrv { get; } = social_media_srv;
    private Lazy<IAccountApplication> AccountApp { get; } = account_app;
    private Lazy<IEmailService> EmailSrv { get; } = email_srv;
    private IMemoryCache ResetLimitCache { get; } = reset_limit_cache;
    private IOptions<ManagementOptions> Options { get; } = options;
    private IOptions<SocialMediaOptions> SocialOptions { get; } = social_options;
    private Lazy<IPlanUsageReader> PlanUsageReader { get; } = plan_usage_reader;

    public async Task<ApiResult<UserModel>> CheckUserPassword(string username, string password)
    {
        var account = await PanelUserRepo.GetUser(username);

        // portal-accessible: Deactivated is blocked with 401 (Docs/22 D12 —
        // VPN suspension is per account and never blocks the panel)
        if (account == null || account.Status == PanelUserStatus.Deactivated || !PasswordHasher.Verify(password, account.Password))
        {
            if (account == null)
            {
                _ = PasswordHasher.Hash(password);

                return RejectedLogin();
            }

            // best-effort: a failing social alert must not turn a wrong-
            // password login into a 500 — the 401 below still goes out
            try
            {
                await SocialMediaSrv.InvalidPasswordAlert(account);
            }
            catch (Exception error)
            {
                Log.Error(error, "Invalid-password social alert failed: user-id={0}, user={1}",
                    account.Id, account.Username);
            }

            if (account.Status != PanelUserStatus.Deactivated)
            {
                await HistoryRepo.Save(new HistoryEntity
                {
                    Target = account.Id,
                    Category = EventCategory.Security,
                    Type = EventType.Critical,
                    Title = "امنیت",
                    Description = "تلاش برای ورود با کلمه عبور اشتباه",
                });
            }

            Log.Warning("Invalid password for {0}, status={1}", account.Username, account.Status);

            return RejectedLogin();
        }

        var target_list = account.Type == PanelUserType.Admin ?
            await PanelUserRepo.GetAllActive() :
            await PanelUserRepo.GetActiveTargetArea(account.Id);

        var target_area = target_list
            .Select(user => new TargetModel
            {
                Username = user.Username,
                Fullname = user.Fullname,
                Email = user.Email,
                AccountPrefix = user.AccountPrefix,
            })
            .ToDictionary(k => k.Username);

        // Docs/22 §3.5 + Docs/31 D1: the account list travels with the login
        // answer so the frontend can render the account switcher without a
        // second round-trip. One overview read: every status, any status,
        // plus the derived «اتمام پلن» flag — Deactivated accounts stay
        // listed so a revival renewal can pick them.
        var vpn_accounts = await VpnAccountRepo.Value.GetAccountsOverview([account.Username]);
        await PlanUsageOverlay.Apply(vpn_accounts, PlanUsageReader.Value);
        var accounts = vpn_accounts.Select(UserVpnAccountModel.Of).ToList();

        Log.Information("[user: {0}] User logged in (vpn-accounts: {1})", account.Username, accounts.Count);

        return new ApiResult<UserModel>
        {
            Code = 200,
            Data = new UserModel
            {
                Username = account.Username,
                Fullname = account.Fullname,
                Email = account.Email,
                Type = account.Type,
                AccountPrefix = account.AccountPrefix,
                CanRenew = account.Type.AtLeast(PanelUserType.Customer),
                CanCreateAccount = account.Type.AtLeast(PanelUserType.AccountCreator) && account.AccountPrefix != null,
                IsManager = account.Type.AtLeast(PanelUserType.Manager),
                IsAdmin = account.Type == PanelUserType.Admin,
                TargetArea = target_area,
                Accounts = accounts,
            },
            Message = "وارد شدید.",
        };
    }

    private static ApiResult<UserModel> RejectedLogin() => new()
    {
        Code = 401,
        Data = null,
        Message = RejectedLoginMessage,
    };

    public async Task<ApiResult> ForgetPassword(string email_mobile)
    {
        email_mobile = email_mobile.Trim();

        if (AccountBusiness.MobileNumberPattern().IsMatch(email_mobile))
        {
            // the limiter runs before the lookup (also for unknown accounts)
            // so it cannot be used as an enumeration oracle; the response
            // stays neutral when the limit is exhausted
            if (!TryConsumeResetRequest(email_mobile))
            {
                return ApiResult.Success("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.");
            }

            // the WhatsApp adapter is a reserved seam: until it ships, every
            // build rejects the mobile channel up front (runtime check — the
            // compile-time #if SOCIAL gates are gone)
            if (SocialOptions.Value.Channel != SocialChannel.WhatsApp)
            {
                return new ApiResult
                {
                    Code = 100,
                    Message = "موبایل هنوز پشتیبانی نشده است!"
                };
            }

            var mobile_account = await PanelUserRepo.GetUserByMobile(email_mobile);

            if (mobile_account is { Status: not PanelUserStatus.Deactivated })
            {
                var mobile_code = await StoreResetCode(mobile_account.Id);

                await SocialMediaSrv.SendResetPasswordLink(mobile_account, mobile_code);

                await HistoryRepo.Save(new HistoryEntity
                {
                    Target = mobile_account.Id,
                    Category = EventCategory.Security,
                    Type = EventType.Information,
                    Title = "امنیت",
                    Description = "درخواست تغییر کلمه عبور (موبایل)",
                });

                Log.Information("Reset-Password message has been sent: user-id={0}", mobile_account.Id);
            }

            return ApiResult.Success("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.");
        }

        if (AccountBusiness.EmailPattern().IsMatch(email_mobile))
        {
            if (!TryConsumeResetRequest(email_mobile))
            {
                return ApiResult.Success("اگر این حساب ثبت شده باشد، ایمیل بازیابی ارسال شد.");
            }

            var account = await PanelUserRepo.GetUserByEmail(email_mobile);

            if (account is { Status: not PanelUserStatus.Deactivated })
            {
                await SendResetCodeViaEmail(account, email_mobile);
            }

            return ApiResult.Success("اگر این حساب ثبت شده باشد، ایمیل بازیابی ارسال شد.");
        }

        // neither pattern: the input is a username (D4)
        return await ForgetPasswordByUsername(email_mobile);
    }

    /// <summary>
    /// D4/D6: the username branch — an account the configured social channel
    /// can reach gets the code there, otherwise a valid email is the
    /// fallback, otherwise the same neutral answer an unknown account gets
    /// (no enumeration signal).
    /// </summary>
    private async Task<ApiResult> ForgetPasswordByUsername(string username)
    {
        if (!TryConsumeResetRequest(username))
        {
            return ApiResult.Success("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.");
        }

        var account = await PanelUserRepo.GetUser(username);

        if (account is { Status: not PanelUserStatus.Deactivated })
        {
            if (SocialMediaSrv.Supports(account))
            {
                var hash_code = await StoreResetCode(account.Id);

                await HistoryRepo.Save(new HistoryEntity
                {
                    Target = account.Id,
                    Category = EventCategory.Security,
                    Type = EventType.Information,
                    Title = "امنیت",
                    Description = "درخواست تغییر کلمه عبور (پیام رسان)",
                });

                try
                {
                    await SocialMediaSrv.SendResetPasswordLink(account, hash_code);
                }
                catch (Exception social_error)
                {
                    // the code stays stored: the user may simply retry later
                    Log.Error(social_error, "Reset-Password social message failed: user-id={0}", account.Id);

                    // delivery fallback: a validated email re-announces the
                    // SAME stored code — a fresh StoreResetCode would retire it
                    if (account.EmailAddress is { } email_address)
                    {
                        try
                        {
                            await EmailSrv.Value.SendResetPasswordLink(account.Fullname, email_address, hash_code);

                            Log.Information("Reset-Password code re-sent by email after social failure: user-id={0}", account.Id);

                            return ApiResult.Success("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.");
                        }
                        catch (Exception email_error)
                        {
                            Log.Error(email_error, "Reset-Password email fallback failed: user-id={0}", account.Id);

                            throw new UserException("ارسال ایمیل ناموفق بود؛ لطفاً بعداً تلاش کنید",
                                $"Reset-password email fallback failed: user-id={account.Id}");
                        }
                    }

                    throw new UserException("ارسال پیام ناموفق بود؛ لطفاً بعداً تلاش کنید",
                        $"Reset-password social message failed: user-id={account.Id}");
                }

                Log.Information("Reset-Password social message has been sent: user-id={0}", account.Id);
            }
            else if (account.EmailAddress != null)
            {
                await SendResetCodeViaEmail(account, account.EmailAddress);
            }
        }

        return ApiResult.Success("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.");
    }

    /// <summary>
    /// Stores one fresh reset code, retiring the account's previous active
    /// codes first. The inserts share the scoped SqlConnection and run one
    /// after the other; only the caller's send afterwards announces the code.
    /// </summary>
    private async Task<string> StoreResetCode(int user_id)
    {
        var hash_code = HashHandler.GenerateHashCode(56, true);

        await ResetPassRepo.Value.ExpireActiveCodes(user_id);

        await ResetPassRepo.Value.AddHashCode(new ResetPassEntity
        {
            UserId = user_id,
            ExpireDate = DateTime.Now.AddDays(1),
            HashCode = hash_code,
        });

        return hash_code;
    }

    private async Task SendResetCodeViaEmail(PanelUserEntity account, string email)
    {
        var hash_code = await StoreResetCode(account.Id);

        await HistoryRepo.Save(new HistoryEntity
        {
            Target = account.Id,
            Category = EventCategory.Security,
            Type = EventType.Information,
            Title = "امنیت",
            Description = "درخواست تغییر کلمه عبور (ایمیل)",
        });

        try
        {
            await EmailSrv.Value.SendResetPasswordLink(account.Fullname, email, hash_code);
        }
        catch (Exception error)
        {
            // the code stays stored: the user may simply retry later
            Log.Error(error, "Reset-Password email failed: user-id={0}", account.Id);

            throw new UserException("ارسال ایمیل ناموفق بود؛ لطفاً بعداً تلاش کنید",
                $"Reset-password email failed: user-id={account.Id}");
        }

        Log.Information("Reset-Password email has been sent: user-id={0}", account.Id);
    }

    /// <summary>
    /// Sliding-window limiter (3 requests per identifier per hour) backed by
    /// the process-wide <see cref="IMemoryCache"/>; every well-formed request
    /// consumes a slot whether or not the account exists.
    /// </summary>
    private bool TryConsumeResetRequest(string email_mobile)
    {
        var key = $"reset-limit|{email_mobile.ToLowerInvariant()}";

        lock (ResetRateLimitLock)
        {
            var now = DateTime.Now;

            if (!ResetLimitCache.TryGetValue(key, out ResetRateWindow? window) || window is null)
            {
                window = new ResetRateWindow();
            }

            while (window.Requests.Count > 0 && window.Requests.Peek() <= now - ResetRateWindowLength)
            {
                window.Requests.Dequeue();
            }

            if (window.Requests.Count >= MaxResetRequestsPerWindow)
            {
                return false;
            }

            window.Requests.Enqueue(now);

            ResetLimitCache.Set(key, window, now + ResetRateWindowLength);

            return true;
        }
    }

    private sealed class ResetRateWindow
    {
        public Queue<DateTime> Requests { get; } = new();
    }

    public async Task<ApiResult> ResetPassword(string code, string password)
    {
        var reset_pass = await ResetPassRepo.Value.GetAccount(code);

        if (reset_pass == null || reset_pass.ExpireDate <= DateTime.Now)
        {
            throw new UserException("این کد منقضی شده است! دوباره تلاش کنید.");
        }
        
        var account = await PanelUserRepo.GetActiveUser(reset_pass.UserId);

        return await AccountApp.Value.ChangePassword(account, password);
    }

    public async Task<ApiResult> Register(RegisterModel model)
    {
        if (!Options.Value.AllowRegistration)
        {
            throw new UserException("ثبت‌نام عمومی فعال نیست!",
                "Public registration is disabled (ManagementOptions:AllowRegistration).", 403);
        }

        var account = AccountBusiness.CreateFromModel(model);

        AccountBusiness.ValidatePassword(model.Password);

        var duplicated = await PanelUserRepo.CheckUniqueData(account.Username, account.Email, account.Mobile);

        if ((duplicated & 1) == 1)
        {
            throw new UserException("این نام کاربری قبلا استفاده شده است!");
        }

        if ((duplicated & 2) == 2)
        {
            throw new UserException("این ایمیل قبلا استفاده شده است!");
        }

        if ((duplicated & 4) == 4)
        {
            throw new UserException("این  شماره همراه قبلا استفاده شده است!");
        }

        account.Password = PasswordHasher.Hash(model.Password ?? string.Empty);
        // Docs/40 D6: the first purchase of a website user is a new account,
        // so registration lands on AccountCreator — a plain Customer could
        // not buy its first plan.
        account.Type = PanelUserType.AccountCreator;
        // Docs/42 D3: the default prefix (= the panel username) keeps the
        // website purchase funnel exactly as it was
        account.AccountPrefix = account.Username;
        await group_assignment.AssignOnCreate(account, actor: null, explicit_group_id: null);

        await PanelUserRepo.Save(account);

        // best-effort: registration must never fail because of the social
        // alert (same contract as the welcome email below)
        try
        {
            await SocialMediaSrv.NewUserRegistrationAlert(account);
        }
        catch (Exception error)
        {
            Log.Error(error, "Registration social alert failed: user-id={0}, user={1}", account.Id, account.Username);
        }

        if (account.Email != null)
        {
            // the address was just submitted in this request — the very same
            // channel ForgetPassword mails — so it needs no validation stamp.
            // Best-effort: registration must never fail because of the email.
            try
            {
                await EmailSrv.Value.SendWelcomeEmail(account.Fullname, account.Email, account.Username);
            }
            catch (Exception error)
            {
                Log.Error(error, "Welcome email failed: user-id={0}, user={1}", account.Id, account.Username);
            }
        }

        Log.Information("New User Registered: ({0}, {1})", account.Username, account.Email);

        return ApiResult.Success("کاربر شما ساخته شد.");
    }
}