using System.Globalization;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Application.Plan;

public static class PurchaseActionParser
{
    private const string NewAccountToken = "n";

    /// <summary>
    /// A missing VPN username is a broken invoice, not user input: it stays an
    /// unwrapped exception. A malformed number is reported as an invalid request.
    /// </summary>
    public static PurchaseAction Parse(string action)
    {
        string? target = null;
        string? owner = null;
        byte? users = null;
        short? days = null;
        int? gigabytes = null;
        int? realm_id = null;
        var is_new_account = false;

        foreach (var token in action.Split('|').Where(token => !string.IsNullOrEmpty(token)))
        {
            if (token == NewAccountToken)
            {
                is_new_account = true;
                continue;
            }

            switch (token.Last())
            {
                case 't': target = token[..^1]; break;
                case 'o': owner = token[..^1]; break;
                case 'u': users = Number<byte>(token, "user-count"); break;
                case 'd': days = Number<short>(token, "days"); break;
                case 'g': gigabytes = Number<int>(token, "gigabytes"); break;
                case 'r': realm_id = Number<int>(token, "realm"); break;
            }
        }

        if (target == null)
        {
            throw new Exception($"Invalid action={action} [target={target}, owner={owner}]");
        }

        return new PurchaseAction(target, owner, realm_id, is_new_account)
        {
            LegacyUsers = users,
            LegacyDays = days,
            LegacyGigabytes = gigabytes,
        };
    }

    private static T Number<T>(string token, string axis) where T : struct, IParsable<T>
    {
        return T.TryParse(token[..^1], CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new UserException("درخواست تمدید نامعتبر است!", $"Invalid renewal action {axis}: {token}");
    }
}
