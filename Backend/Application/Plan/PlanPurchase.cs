using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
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

    /// <summary>The active plans of the pricing group for a realm, without their scripts.</summary>
    Task<List<PricingPlanChoice>> List(PanelUserEntity actor, PanelUserEntity target, int? realm_id);

    /// <summary>
    /// Quotes a purchase. <paramref name="plan_id"/> null means the group must
    /// offer exactly one plan; every axis the plan constrains must be sent.
    /// </summary>
    Task<PlanQuote> Quote(PanelUserEntity actor, PanelUserEntity target, int? realm_id, int? plan_id,
        byte? users, short? days, int? gigabytes, int? bandwidth, PlanStateEntity? state);
}

class PlanPurchase(
    IPricingPlanRepository plans,
    IUserGroupRepository groups,
    IPriceCalculator calculator) : IPlanPurchase
{
    public async Task<int> PricingGroupId(PanelUserEntity actor, PanelUserEntity target)
    {
        var group_id = actor.Type == PanelUserType.Admin ? target.GroupId : actor.GroupId;
        if (group_id != null) return group_id.Value;

        var website = await groups.GetByCode(UserGroupEntity.WebsiteCode)
                      ?? throw new UserException("گروه پیش‌فرض وب‌سایت پیدا نشد!");

        return website.Id;
    }

    public async Task<List<PricingPlanChoice>> List(PanelUserEntity actor, PanelUserEntity target, int? realm_id)
    {
        return await plans.GetForPurchase(await PricingGroupId(actor, target), realm_id);
    }

    public async Task<PlanQuote> Quote(PanelUserEntity actor, PanelUserEntity target, int? realm_id, int? plan_id,
        byte? users, short? days, int? gigabytes, int? bandwidth, PlanStateEntity? state)
    {
        var available = await List(actor, target, realm_id);

        if (plan_id == null && available.Count == 0)
        {
            throw new UserException("هیچ پلن فعالی برای گروه شما تعریف نشده است!",
                $"Pricing group of actor={actor.Username}, target={target.Username}, realm={realm_id} has no active plan");
        }

        var choice = plan_id == null
            ? available.Count == 1
                ? available[0]
                : throw new UserException("پلن خرید مشخص نشده است!",
                    $"Pricing group has {available.Count} plans and no plan id was sent")
            : available.FirstOrDefault(row => row.Id == plan_id)
              ?? throw new UserException("این پلن برای این خرید در دسترس نیست!",
                  $"Plan {plan_id} is not in the pricing group for actor={actor.Username}, target={target.Username}, realm={realm_id}");

        // the script is read for the one plan that is quoted
        var plan = await plans.GetForQuote(choice.Id)
                   ?? throw new UserException("این پلن برای این خرید در دسترس نیست!",
                       $"Plan {choice.Id} left the pricing group while quoting it");

        var traffic = gigabytes is int gigs ? gigs * StaticValues.BytesInGigLong : (long?)null;
        EnsureAxis(plan.ConnectionsBase, plan.ConnectionsCeiling, users, "اتصال");
        EnsureAxis(plan.DaysBase, plan.DaysCeiling, days, "روز");
        EnsureAxis(plan.TrafficBase, plan.TrafficCeiling, traffic, "ترافیک");
        EnsureAxis(plan.BandwidthBase, plan.BandwidthCeiling, bandwidth, "پهنای‌باند");

        var connections_set = Set(plan.ConnectionsBase, plan.ConnectionsCeiling);
        var days_set = Set(plan.DaysBase, plan.DaysCeiling);
        var traffic_set = Set(plan.TrafficBase, plan.TrafficCeiling);
        var bandwidth_set = Set(plan.BandwidthBase, plan.BandwidthCeiling);

        var input = new PlanCalcInput
        {
            PlanId = plan.Id,
            GroupCode = plan.GroupCode,
            Users = connections_set ? users : null,
            Days = days_set ? days : null,
            TrafficBytes = traffic_set ? traffic : null,
            Bandwidth = bandwidth_set ? bandwidth : null,
            StateUsers = state?.SimultaneousUser,
            StateDays = state?.TimeLimitInDays,
            StateTrafficBytes = state?.TrafficLimit,
            StateBandwidth = state?.RateLimitInMeg,
            StateBandwidthBurst = state?.RateLimitBurstInMeg,
        };

        var package = await calculator.CalculatePackage(plan.Id, plan.CalculatorCode, input);

        // a constrained axis takes the client's value, an open one the calculator's (Docs/29)
        var quote = package with
        {
            Connections = connections_set ? users : package.Connections,
            Days = days_set ? days : package.Days,
            TrafficBytes = traffic_set ? traffic : package.TrafficBytes,
            Bandwidth = bandwidth_set ? bandwidth : package.Bandwidth,
            // Docs/39 D3: host-stamped from the plan row, never a script output
            StartsOnFirstAuth = plan.StartsOnFirstAuth,
            ActivationDeadlineDays = plan.ActivationDeadlineDays,
        };

        // Docs/39 D11: a first-auth plan without a time window is a contract break
        if (quote.StartsOnFirstAuth)
        {
            if (quote.Days is null)
            {
                throw new UserException("پلن «شروع با اولین اتصال» باید مدت زمان محدود داشته باشد!",
                    $"A first-auth plan must quote a finite Days axis: plan={plan.Id}, group={plan.GroupCode}");
            }

            if (quote.ActivationDeadlineDays is not short deadline || deadline < 1)
            {
                throw new UserException("مهلت فعال‌سازی این پلن معتبر نیست!",
                    $"A first-auth plan must carry an activation deadline: plan={plan.Id}, deadline={quote.ActivationDeadlineDays}");
            }
        }

        return quote;
    }

    /// <summary>An axis is constrained only when both of its limits are set; the table's CHECKs keep the pair whole.</summary>
    private static bool Set<T>(T? floor, T? ceiling) where T : struct => floor != null && ceiling != null;

    private static void EnsureAxis<T>(T? floor, T? ceiling, T? value, string title)
        where T : struct, IComparable<T>
    {
        // An unset axis is not part of the client's choice. A sent value is
        // dropped so it cannot override the calculator.
        if (!Set(floor, ceiling)) return;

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
