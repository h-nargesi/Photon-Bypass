using System.Security.Cryptography;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Xui.WebService;

namespace PhotonBypass.Xui.Application;

/// <summary>
/// Field encodings for the x-ui client payload (Docs/16 D13; Docs/50 D2/D7 as amended
/// 2026-12-26). The counter is never reset, so the allowance is encoded against the live
/// counter: <c>total = live counter + the current grant's remaining traffic</c>, and the
/// expiry is always overridden with the grant's own end. <c>totalGB</c> is bytes (0 =
/// unlimited), <c>expiryTime</c> a unix-ms epoch (0 = never), <c>limitIp</c> the grant's
/// connection count.
/// </summary>
public static class XuiEncoding
{
    /// <summary>
    /// The client payload of one grant. Docs/46 D5: the updateClient call replaces the
    /// stored client with the payload's object, so the built client carries the live
    /// subscription fields — an update echoes them from <paramref name="live_client"/>, a
    /// fresh client gets a generated subId of x-ui's shape. <c>reset</c> is always 0: a
    /// periodic reset by x-ui itself would void the anchor.
    /// </summary>
    public static XuiClientModel BuildClient(string email, string uuid, RenewalEntity grant, long live_counter,
        XuiClientModel? live_client = null)
    {
        return new XuiClientModel
        {
            Email = email,
            Uuid = uuid,
            Enable = true,
            TotalTrafficBytes = TotalOf(grant, live_counter),
            ExpiryTime = ToExpiryTime(grant),
            LimitIp = grant.SimultaneousUser ?? 0,
            SubId = string.IsNullOrWhiteSpace(live_client?.SubId) ? GenerateSubId() : live_client!.SubId,
            TgId = live_client?.TgId,
            Flow = live_client?.Flow,
            Reset = 0,
        };
    }

    /// <summary>
    /// The grant's own traffic usage: a sequential grant counts from its offset
    /// (<c>UsageAtStart</c>); a legacy head's <c>TrafficUsed</c> is its own usage, because the
    /// previous release reset the counter at every push.
    /// </summary>
    public static long UsedOf(RenewalEntity grant)
    {
        return grant.State == null
            ? grant.TrafficUsed
            : grant.UsageAtStart is { } offset ? Math.Max(0, grant.TrafficUsed - offset) : 0;
    }

    /// <summary>The grant's remaining traffic; null = unlimited.</summary>
    public static long? RemainingOf(RenewalEntity grant)
    {
        // a legacy head's allowance is its stacked column (Docs/17 D16), its own share as the pre-D16 fallback
        var quota = grant.State == null ? grant.CumulativeTrafficLeft ?? grant.TrafficLimit : grant.TrafficLimit;

        return quota is { } limit ? Math.Max(0, limit - UsedOf(grant)) : null;
    }

    /// <summary><c>total = live counter + remaining</c>; 0 = unlimited.</summary>
    public static long TotalOf(RenewalEntity grant, long live_counter)
    {
        return RemainingOf(grant) is { } remaining ? live_counter + remaining : 0;
    }

    /// <summary>
    /// The grant's own end, overridden on every push: a legacy head keeps its stacked expiry;
    /// a pending first-auth grant carries its activation deadline; an activated first-auth
    /// grant ends activation + days; an ordinary grant ends its start + days. 0 = no limit.
    /// </summary>
    public static long ToExpiryTime(RenewalEntity grant)
    {
        DateTime? expiry;

        if (grant.State == null)
        {
            // a legacy head keeps its stacked expiry; a pre-D16 row falls back to purchase + days
            expiry = grant.ExpirationDate
                     ?? (grant.TimeLimitInDays is { } legacy_days ? grant.Created.AddDays(legacy_days) : null);
        }
        else if (grant.FirstAuth && grant.ActivationDate == null)
        {
            expiry = grant.ExpirationDate;
        }
        else if (grant.FirstAuth)
        {
            expiry = grant.TimeLimitInDays is { } fa_days ? grant.ActivationDate!.Value.AddDays(fa_days) : null;
        }
        else
        {
            var start = grant.StartAt ?? grant.Created;
            expiry = grant.TimeLimitInDays is { } days ? start.AddDays(days) : null;
        }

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
