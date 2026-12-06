using System.Text;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Tools;

namespace PhotonBypass.Domain.Plan.Business;

public static class PlanStateBusiness
{
    private const float AccountFinishingStatePercent = 10f;

    public static bool IsFinishing(this PlanStateEntity entity)
    {
        return entity.TimeLeftPercent < AccountFinishingStatePercent ||
               entity.TrafficLeftPercent < AccountFinishingStatePercent;
    }

    /// <summary>
    /// The derived «اتمام پلن» display state (Docs/31 D2): the account keeps
    /// its stored status, but the latest plan's time or traffic is spent —
    /// the same predicate the abandonment lifecycle uses. NULL axes are
    /// unlimited (Docs/29) and never exhaust; an account without a renewal
    /// never shows the state. A pending first-auth plan keeps its time axis
    /// exempt: the initial date is the activation deadline, not a consumption
    /// countdown (Docs/39 D8).
    /// </summary>
    public static bool IsExhausted(bool has_plan, DateTime? expiration_date, long? traffic_left, bool activation_pending = false)
    {
        return has_plan &&
               (traffic_left.HasValue && traffic_left.Value < StaticValues.BytesInMegLong ||
                !activation_pending && expiration_date.HasValue && expiration_date.Value <= DateTime.Now);
    }

    /// <summary>
    /// Docs/39 D8: the latest plan is first-auth and its activation is still
    /// pending — the badge shows «شروع نشده» and the finish-service warning
    /// skips it; the abandonment sweep deliberately does not.
    /// </summary>
    public static bool IsActivationPending(bool has_plan, bool first_auth, DateTime? activation_date)
    {
        return has_plan && first_auth && activation_date == null;
    }

    public static string? GetRemainsTitle(this PlanStateEntity entity)
    {
        // Docs/39 D8: a pending first-auth plan has no countdown — its stored
        // date is the activation deadline, so the title says what starts it
        if (entity.FirstAuth && entity.ActivationDate == null)
        {
            return entity.ExpirationDate.HasValue
                ? $"شروع با اولین اتصال (مهلت تا {entity.ExpirationDate.Value.ToPersianString()})"
                : "شروع با اولین اتصال";
        }

        var result = new StringBuilder();

        if (entity.TrafficLeft.HasValue)
        {
            result.Append($" و {entity.GetTrafficLeftInGig()} گیگ باقی مانده");
        }

        if (entity.TimeLeft.HasValue)
        {
            var left_days = entity.TimeLeft.Value.Days;
            var left_hours = entity.TimeLeft.Value.Hours;

            if (left_days > 0)
            {
                result.Append($" و {left_days} روز");
            }

            if (left_hours > 0)
            {
                result.Append($" و {left_hours} ساعت");
            }
        }

        return result.Length > 0 ? result.Remove(0, 3).ToString() : null;
    }

    public static double? GetTrafficLimitInGig(this PlanStateEntity entity)
    {
        return entity.TrafficLimit.HasValue ? Math.Round(entity.TrafficLimit.Value / StaticValues.BytesInGigDouble, 2) : null;
    }

    public static double GetTrafficUsedInGig(this PlanStateEntity entity)
    {
        return Math.Round(entity.TrafficUsed / StaticValues.BytesInGigDouble, 2);
    }

    public static double? GetTrafficLeftInGig(this PlanStateEntity entity)
    {
        return entity.TrafficLeft.HasValue ? Math.Round(entity.TrafficLeft.Value / StaticValues.BytesInGigDouble, 2) : null;
    }
}