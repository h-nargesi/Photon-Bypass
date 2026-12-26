using System.Text;
using PhotonBypass.Domain.Plan.Timeline;
using PhotonBypass.Tools;

namespace PhotonBypass.Domain.Plan.Business;

/// <summary>
/// The display strings of the evaluated timeline (Docs/50 D3): the current grant's remaining
/// title — the grant's own time and traffic, never the stacked merged view.
/// </summary>
public static class GrantTitles
{
    /// <summary>
    /// The dashboard's remaining title of the current grant: a pending first-auth grant says
    /// what starts it and its deadline (Docs/39 D8); an active grant its own remaining
    /// traffic and time.
    /// </summary>
    public static string? RemainsTitle(GrantView current, DateTime now)
    {
        if (current.State == GrantState.PendingActivation)
        {
            return current.EndAt.HasValue
                ? $"شروع با اولین اتصال (مهلت تا {current.EndAt.Value.ToPersianString()})"
                : "شروع با اولین اتصال";
        }

        var result = new StringBuilder();

        if (current.TrafficLeft.HasValue)
        {
            result.Append($" و {Math.Round(current.TrafficLeft.Value / StaticValues.BytesInGigDouble, 2)} گیگ باقی مانده");
        }

        if (current.EndAt is { } end && end > now)
        {
            var left = end - now;

            if (left.Days > 0)
            {
                result.Append($" و {left.Days} روز");
            }

            if (left.Hours > 0)
            {
                result.Append($" و {left.Hours} ساعت");
            }
        }

        return result.Length > 0 ? result.Remove(0, 3).ToString() : null;
    }
}
