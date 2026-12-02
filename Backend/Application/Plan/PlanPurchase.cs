using System.Text.Json;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Application.Plan;

/// <summary>
/// One function picks the pricing group. Estimate, renewal and a new account
/// all quote through <see cref="Quote"/>.
/// </summary>
public interface IPlanPurchase
{
    Task<int> PricingGroupId(PanelUserEntity actor, PanelUserEntity target);

    Task<List<PricingPlanEntity>> List(PanelUserEntity actor, PanelUserEntity target, int? realm_id);

    Task<PlanQuote> Quote(PanelUserEntity actor, PanelUserEntity target, int? realm_id, int plan_id,
        byte? users, short? days, int? gigabytes, int? bandwidth, PlanStateEntity? state);
}

class PlanPurchase(
    IPricingPlanRepository plans,
    IUserGroupRepository groups,
    IPriceCalculator calculator) : IPlanPurchase
{
    public async Task<int> PricingGroupId(PanelUserEntity actor, PanelUserEntity target)
    {
        var group_id = actor.Role == AccountRole.Admin ? target.GroupId : actor.GroupId;
        if (group_id != null) return group_id.Value;

        var website = await groups.GetByCode(UserGroupEntity.WebsiteCode)
                      ?? throw new UserException("گروه پیش‌فرض وب‌سایت پیدا نشد!");

        return website.Id;
    }

    public async Task<List<PricingPlanEntity>> List(PanelUserEntity actor, PanelUserEntity target, int? realm_id)
    {
        return await plans.GetForPurchase(await PricingGroupId(actor, target), realm_id);
    }

    public async Task<PlanQuote> Quote(PanelUserEntity actor, PanelUserEntity target, int? realm_id, int plan_id,
        byte? users, short? days, int? gigabytes, int? bandwidth, PlanStateEntity? state)
    {
        var available = await List(actor, target, realm_id);
        var plan = plan_id == 0
            ? available.Count == 1
                ? available[0]
                : throw new UserException("پلن خرید مشخص نشده است!",
                    $"Pricing group has {available.Count} plans and no plan id was sent")
            : available.FirstOrDefault(row => row.Id == plan_id)
              ?? throw new UserException("این پلن برای این خرید در دسترس نیست!",
                  $"Plan {plan_id} is not in the pricing group for actor={actor.Username}, target={target.Username}, realm={realm_id}");

        var traffic = gigabytes is int gigs ? gigs * StaticValues.BytesInGigLong : (long?)null;
        EnsureAxis(plan.ConnectionsBase, plan.ConnectionsCeiling, users, "اتصال");
        EnsureAxis(plan.DaysBase, plan.DaysCeiling, days, "روز");
        EnsureAxis(plan.TrafficBase, plan.TrafficCeiling, traffic, "ترافیک");
        EnsureAxis(plan.BandwidthBase, plan.BandwidthCeiling, bandwidth, "پهنای‌باند");

        var group = await groups.GetById(plan.GroupId);
        var input = new PlanCalcInput
        {
            PlanId = plan.Id,
            GroupCode = group?.Code ?? "",
            Users = plan.ConnectionsBase == null ? null : users,
            Days = plan.DaysBase == null ? null : days,
            TrafficBytes = plan.TrafficBase == null ? null : traffic,
            Bandwidth = plan.BandwidthBase == null ? null : bandwidth,
            StateUsers = state?.SimultaneousUser,
            StateDays = state?.TimeLimitInDays,
            StateTrafficBytes = state?.TrafficLimit,
            StateBandwidth = state?.RateLimitInMeg,
        };

        var package = await calculator.CalculatePackage(plan.Id, plan.CalculatorCode, input);

        return new PlanQuote
        {
            PlanId = plan.Id,
            Price = package.Price,
            Connections = plan.ConnectionsBase == null ? package.Connections : users,
            Days = plan.DaysBase == null ? package.Days : days,
            TrafficBytes = plan.TrafficBase == null ? package.TrafficBytes : traffic,
            Bandwidth = plan.BandwidthBase == null ? package.Bandwidth : bandwidth,
        };
    }

    private static void EnsureAxis<T>(T? floor, T? ceiling, T? value, string title)
        where T : struct, IComparable<T>
    {
        var set = floor != null && ceiling != null;

        // An unset axis is not part of the client's choice. A sent value is
        // dropped so it cannot override the calculator.
        if (!set) return;

        if (value == null)
        {
            throw new UserException($"مقدار {title} را انتخاب کنید!");
        }

        if (value.Value.CompareTo(floor!.Value) < 0 || value.Value.CompareTo(ceiling!.Value) > 0)
        {
            throw new UserException($"مقدار {title} خارج از محدودهٔ پلن است!");
        }

        if (!IsMultiple(floor.Value, value.Value))
        {
            throw new UserException($"مقدار {title} باید مضرب پایهٔ پلن باشد!");
        }
    }

    private static bool IsMultiple<T>(T step, T value) where T : struct
    {
        return (step, value) switch
        {
            (int s, int v) => s > 0 && v % s == 0,
            (long s, long v) => s > 0 && v % s == 0,
            (byte s, byte v) => s > 0 && v % s == 0,
            _ => false,
        };
    }
}
