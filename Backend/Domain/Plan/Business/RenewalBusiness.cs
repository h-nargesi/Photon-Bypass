using System.Text;
using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Domain.Plan.Business;

public static class RenewalBusiness
{
    public const int UpdateTrafficDataTimeSecondLimit = 300;

    public static string GetPlanTitle(this IRenewalEntity entity)
    {
        var result = new StringBuilder();

        if (entity.TrafficLimit.HasValue)
        {
            result.Append($" و {(int)(entity.TrafficLimit / StaticValues.BytesInGigDouble)} گیگی");
        }

        if (entity.TimeLimitInDays.HasValue)
        {
            result.Append($" و {entity.TimeLimitInDays} روزه");
        }

        result.Append(entity.SimultaneousUser.HasValue
            ? $" و {entity.SimultaneousUser} کاربره"
            : " و اتصال نامحدود");

        // Docs/39 D12: the lifecycle flag rides every plan title (invoice, wallet debit, history)
        if (entity.FirstAuth)
        {
            result.Append(" (شروع با اولین اتصال)");
        }

        if (result.Length > 0) result.Remove(0, 3);

        return result.ToString();
    }

    public static double? GetTrafficLimitInGig(this RenewalEntity entity)
    {
        return entity.TrafficLimit.HasValue ? Math.Round(entity.TrafficLimit.Value / StaticValues.BytesInGigDouble, 2) : null;
    }
}
