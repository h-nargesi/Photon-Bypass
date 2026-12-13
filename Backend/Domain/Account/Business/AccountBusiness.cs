using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Domain.Account.Business;

public static partial class AccountBusiness
{
    public const int MaxDaysDeactivatePlanToDelete = 40;
    public const int DelayBetweenWarnings = 20;
    public const int MaxDaysDeactivatePlanToDisable = 7;
    public const string PicturePath = "map/to/picture/";

    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 48;

    /// <summary>
    /// Upper bound of a VPN username (Docs/22 D3): the 18-char panel pattern
    /// cannot carry the mandatory prefix plus a readable suffix.
    /// </summary>
    public const int VpnUsernameMaxLength = 32;

    /// <summary>
    /// Upper bound of the account-prefix column (Docs/42): the 3..18 window
    /// of <see cref="AccountPrefixPattern"/> covers every possible panel
    /// username, so the default prefix (= the username) always fits.
    /// </summary>
    public const int AccountPrefixMaxLength = 18;

    /// <summary>
    /// Enforces the portal-password policy server-side. The frontend already
    /// applies the very same contract (register/change-password forms use
    /// <c>PasswordValidators.ValidationPattern</c> with an 8..48 length window);
    /// every path that sets a password — register, reset-pass, change-pass and
    /// the admin/manager set-password — must call this so bypassing the UI
    /// cannot produce a weak or empty password.
    /// </summary>
    public static void ValidatePassword([NotNull] string? password)
    {
        if (string.IsNullOrWhiteSpace(password) ||
            password.Length is < PasswordMinLength or > PasswordMaxLength ||
            !PasswordPattern().Match(password).Success)
        {
            throw new UserException(
                $"کلمه عبور باید حداقل {PasswordMinLength} کاراکتر و شامل عدد، حروف کوچک و بزرگ انگلیسی یا فارسی باشد!",
                $"Invalid password: length={password?.Length ?? 0}, " +
                $"policy=[{PasswordMinLength}..{PasswordMaxLength}] chars, one digit + (mixed-case latin or persian letters)");
        }
    }

    [GeneratedRegex(@"(?=.*[\d\u06F0-\u06F9])((?=.*[a-z])(?=.*[A-Z])|(?=.*[\u0622-\u0648\u067E-\u06CC])).+")]
    private static partial Regex PasswordPattern();

    public static PanelUserEntity CreateFromModel(RegisterModel model)
    {
        if (string.IsNullOrWhiteSpace(model.Username))
        {
            throw new UserException("نام کاربری خالیست!");
        }

        if (!UsernamePattern().Match(model.Username).Success)
        {
            throw new UserException("این نام کاربری غیرمجاز است!", $"Invalid Username: {model.Username}");
        }

        var account = new PanelUserEntity
        {
            Username = model.Username,
        };

        account.SetFromModel(model);

        return account;
    }

    public static void SetFromModel(this PanelUserEntity account, EditUserModel model)
    {
        if (string.IsNullOrWhiteSpace(model.Email) && string.IsNullOrWhiteSpace(model.Mobile))
        {
            throw new UserException("حداقل یکی از دو فیلد موبایل یا ایمیل باید پر باشد!");
        }

        if (string.IsNullOrWhiteSpace(model.Email))
        {
            account.Email = null;
            account.IsEmailValid = false;
        }
        else if (!EmailPattern().Match(model.Email).Success)
        {
            throw new UserException("این ایمیل غیرمجاز است!", $"Invalid Email: {model.Email}");
        }
        else
        {
            if (account.Email != model.Email)
                account.IsEmailValid = false;

            account.Email = model.Email;
        }

        if (string.IsNullOrWhiteSpace(model.Mobile))
        {
            account.Mobile = null;
            account.IsMobileValid = false;
        }
        else if (!MobileNumberPattern().Match(model.Mobile).Success)
        {
            throw new UserException("این شماره موبایل غیرمجاز است!", $"Invalid Mobile: {model.Mobile}");
        }
        else
        {
            if (model.Mobile.StartsWith('0'))
                model.Mobile = "+98" + model.Mobile[1..];

            if (account.Mobile != model.Mobile)
                account.IsMobileValid = false;

            account.Mobile = model.Mobile;
        }

        account.Name = model.Firstname;
        account.Surname = model.Lastname;
    }

    public static double IsReachedMaxInactivityDaysToDisable(this VpnAccountEntity account, DateTime? last_connect_time)
    {
        var last_activity = last_connect_time ?? account.Created;

        var expired_days = (DateTime.Now - last_activity).TotalDays - MaxDaysDeactivatePlanToDisable;

        return expired_days < 0 ? 0 : expired_days;
    }

    public static double IsReachedMaxInactivityDaysToDelete(this VpnAccountEntity account, DateTime? last_connect_time)
    {
        var last_activity = last_connect_time ?? account.Created;

        var expired_days = (DateTime.Now - last_activity).TotalDays - MaxDaysDeactivatePlanToDelete;

        return expired_days < 0 ? 0 : expired_days;
    }

    public static bool OverWarningTime(this VpnAccountEntity account)
    {
        return account.LastWarningTime.HasValue &&
               (DateTime.Now - account.LastWarningTime.Value).TotalHours < DelayBetweenWarnings;
    }

    public static void UpdateWarningTime(this VpnAccountEntity account)
    {
        account.LastWarningTime = DateTime.Now;
    }

    /// <summary>
    /// Validates an account prefix (Docs/42): 3..<see cref="AccountPrefixMaxLength"/>
    /// chars, letter-start, username charset. The window covers the panel
    /// username pattern, so the register/create default (= the username)
    /// always passes.
    /// </summary>
    public static void ValidateAccountPrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix) ||
            prefix.Length > AccountPrefixMaxLength ||
            !AccountPrefixPattern().Match(prefix).Success)
        {
            throw new UserException(
                $"پیشوند اکانت باید بین ۳ تا {AccountPrefixMaxLength} کاراکتر، با حرف انگلیسی شروع شود و فقط شامل حروف انگلیسی، رقم، خط تیره و زیرخط باشد!",
                $"Invalid account prefix (Docs/42): value={prefix}");
        }
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_-]{1,16}[a-zA-Z0-9]$")]
    private static partial Regex AccountPrefixPattern();

    /// <summary>
    /// Validates a VPN username against the D3 rule (Docs/22, base amended
    /// by Docs/42): it must start with the owner's account prefix (formerly
    /// the panel username), the suffix may only use the username charset,
    /// and the total length stays within <see cref="VpnUsernameMaxLength"/>.
    /// An empty suffix (VPN username == prefix) is allowed — the first
    /// account of a user defaults to it.
    /// </summary>
    public static void ValidateVpnUsername(string base_username, string vpn_username)
    {
        if (string.IsNullOrWhiteSpace(vpn_username) ||
            vpn_username.Length > VpnUsernameMaxLength ||
            !vpn_username.StartsWith(base_username, StringComparison.Ordinal) ||
            !VpnUsernameSuffixPattern().Match(vpn_username[base_username.Length..]).Success)
        {
            throw new UserException(
                $"نام کاربری VPN باید با «{base_username}» شروع شود، حداکثر {VpnUsernameMaxLength} کاراکتر و فقط شامل حروف انگلیسی، رقم، خط تیره و زیرخط باشد!",
                $"Invalid VPN username (Docs/22 D3): base={base_username}, value={vpn_username}");
        }
    }

    /// <summary>
    /// The shape every VPN username carries regardless of its base
    /// (Docs/42 D6): letter-start, username charset, within
    /// <see cref="VpnUsernameMaxLength"/>. The settlement of an issued
    /// invoice checks exactly this — never the base, which the owner may
    /// have changed or cleared between issue and settlement.
    /// </summary>
    public static void ValidateVpnUsernameShape(string vpn_username)
    {
        if (string.IsNullOrWhiteSpace(vpn_username) ||
            vpn_username.Length > VpnUsernameMaxLength ||
            !VpnUsernameShapePattern().Match(vpn_username).Success)
        {
            throw new UserException(
                $"نام کاربری VPN حداکثر {VpnUsernameMaxLength} کاراکتر و فقط شامل حروف انگلیسی، رقم، خط تیره و زیرخط و با حرف انگلیسی شروع شود!",
                $"Invalid VPN username shape (Docs/22 D3): value={vpn_username}");
        }
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_-]*$")]
    private static partial Regex VpnUsernameShapePattern();

    [GeneratedRegex("^[a-zA-Z0-9_-]*$")]
    private static partial Regex VpnUsernameSuffixPattern();

    /// <summary>
    /// D3 system suggestion: the bare base (the owner's account prefix
    /// since Docs/42) first, then the first free incremental numeric
    /// suffix. The caller re-checks uniqueness at insert time — a
    /// concurrent claim is settled by the unique index.
    /// </summary>
    public static IEnumerable<string> SuggestVpnUsernameSequence(string base_username)
    {
        yield return base_username;

        for (var suffix = 2; ; suffix++)
        {
            var candidate = base_username + suffix;

            if (candidate.Length > VpnUsernameMaxLength)
            {
                yield break;
            }

            yield return candidate;
        }
    }

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9_\-\.]{3,16}[a-zA-Z0-9]$")]
    public static partial Regex UsernamePattern();

    [GeneratedRegex(@"^[\w-\.]+@([\w-]+\.)+[\w-]{2,4}$")]
    public static partial Regex EmailPattern();

    [GeneratedRegex(@"^(\+\d{2}|0)\d{10}$")]
    public static partial Regex MobileNumberPattern();
}
