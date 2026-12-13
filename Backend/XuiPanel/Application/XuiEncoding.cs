using System.Security.Cryptography;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Xui.WebService;

namespace PhotonBypass.Xui.Application;

/// <summary>
/// Field encodings for the x-ui client payload (Docs/16 D13, Docs/17 D16):
/// each enforcement push carries the stacked quota with a counter reset — the
/// pair encodes "this much is left"; neither half is a grant of its own
/// (Docs/43 §۱). The stacking input is made real right before the push by the
/// on-demand usage sync (Docs/43 D1).
/// Contract code-verified from alireza0/x-ui v1.12.0 and v1.14.0 source:
/// `totalGB` is bytes (0 = unlimited), `expiryTime` is a unix-ms epoch where
/// 0 = never, `limitIp` maps SimultaneousUser.
/// </summary>
public static class XuiEncoding
{
    /// <summary>
    /// Docs/46 D5: the updateClient call replaces the stored client with the
    /// payload's object, so the built client must carry the live subscription
    /// fields — an update echoes them from <paramref name="live_client"/>, a
    /// fresh client gets a generated subId of x-ui's shape (16 lowercase
    /// alphanumeric characters), healing one a previous push wiped.
    /// </summary>
    public static XuiClientModel BuildClient(string email, string uuid, RenewalEntity renewal, XuiClientModel? live_client = null)
    {
        return new XuiClientModel
        {
            Email = email,
            Uuid = uuid,
            Enable = true,
            // D16: the pushed total is the stacked remaining (cumulative
            // remaining at purchase + this renewal's share), not the new
            // share alone. Rows written before D16 (stacked column NULL with
            // a limited TrafficLimit) fall back to their own share; 0 = unlimited.
            TotalTrafficBytes = renewal.CumulativeTrafficLeft ?? renewal.TrafficLimit ?? 0,
            ExpiryTime = ToExpiryTime(renewal),
            LimitIp = renewal.SimultaneousUser ?? 0,
            SubId = string.IsNullOrWhiteSpace(live_client?.SubId) ? GenerateSubId() : live_client!.SubId,
            TgId = live_client?.TgId,
            Flow = live_client?.Flow,
            Reset = live_client?.Reset,
        };
    }

    public static long ToExpiryTime(RenewalEntity renewal)
    {
        var expiry = renewal.ExpirationDate
                     ?? (renewal.TimeLimitInDays.HasValue
                         ? (DateTime?)DateTime.Now.AddDays(renewal.TimeLimitInDays.Value)
                         : null);

        return expiry.HasValue ? new DateTimeOffset(expiry.Value).ToUnixTimeMilliseconds() : 0;
    }

    /// <summary>x-ui generates 16 lowercase alphanumeric subIds; this panel generates the same shape.</summary>
    private static string GenerateSubId()
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
        var chars = new char[SubIdLength];

        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(chars);
    }

    private const int SubIdLength = 16;
}
