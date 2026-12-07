using System.Text.RegularExpressions;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;

namespace PhotonBypass.Application.Management;

/// <summary>Admin-only pricing-plan catalog (Docs/33). Managers and users never see it.</summary>
public interface IPricingPlanApplication
{
    Task<ApiResult<List<PricingPlanRowModel>>> GetList();

    Task<ApiResult> Save(SavePricingPlanModel model);

    Task<ApiResult> Delete(int id);

    /// <summary>
    /// The calculator tester of the plan editor (Docs/33 D10): runs the
    /// textarea's draft script, uncached, with the admin's input.
    /// </summary>
    Task<ApiResult<PlanQuote>> Test(TestPricingPlanModel model);
}

/// <summary>
/// The admin editor of <see cref="PricingPlanEntity"/> (Docs/33). The name
/// and the group are create-only like the code of a user group; several
/// active plans per group are storable — the purchase picker that makes
/// them selectable is a separate open item (Docs/12).
/// </summary>
class PricingPlanApplication(
    IPricingPlanRepository plans,
    Lazy<IUserGroupRepository> groups,
    Lazy<IRealmRepository> realms,
    Lazy<IPriceCalculator> calculator,
    Lazy<ISelfServiceGuard> self_service_guard) : IPricingPlanApplication
{
    private const int NameMaxLength = 32;

    private const int TitleMaxLength = 50;

    private const int DescriptionMaxLength = 255;

    /// <summary><c>Renewal.TimeLimitInDays</c> is SMALLINT.</summary>
    private const int MaxDaysCeiling = 32767;

    /// <summary><c>Renewal.RateLimitInMeg</c> and the connections columns are TINYINT.</summary>
    private const int MaxByteCeiling = 255;

    private static readonly Regex NamePattern = new($"^[a-z][a-z0-9-]{{0,{NameMaxLength - 1}}}$", RegexOptions.Compiled);

    private IPricingPlanRepository Plans { get; } = plans;

    private Lazy<IUserGroupRepository> Groups { get; } = groups;

    private Lazy<IRealmRepository> Realms { get; } = realms;

    private Lazy<IPriceCalculator> Calculator { get; } = calculator;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    public async Task<ApiResult<List<PricingPlanRowModel>>> GetList()
    {
        await RequireAdmin();

        var rows = await Plans.GetAll();
        var plan_realms = await Plans.GetRealms([.. rows.Select(plan => plan.Id)]);
        var group_map = (await Groups.Value.GetAll()).ToDictionary(group => group.Id);

        var items = rows.Select(plan =>
        {
            var group = group_map[plan.GroupId];

            return new PricingPlanRowModel
            {
                Id = plan.Id,
                GroupId = plan.GroupId,
                GroupCode = group.Code,
                GroupTitle = group.Title,
                Name = plan.Name,
                Title = plan.Title,
                Description = plan.Description,
                CalculatorCode = plan.CalculatorCode,
                Active = plan.Active,
                IsSystem = plan.Name == PricingPlanEntity.WebsiteName,
                StartsOnFirstAuth = plan.StartsOnFirstAuth,
                ActivationDeadlineDays = plan.ActivationDeadlineDays,
                DaysBase = plan.DaysBase,
                DaysCeiling = plan.DaysCeiling,
                TrafficBase = plan.TrafficBase,
                TrafficCeiling = plan.TrafficCeiling,
                ConnectionsBase = plan.ConnectionsBase,
                ConnectionsCeiling = plan.ConnectionsCeiling,
                BandwidthBase = plan.BandwidthBase,
                BandwidthCeiling = plan.BandwidthCeiling,
                RealmIds = plan_realms.TryGetValue(plan.Id, out var realm_ids) ? realm_ids : [],
                Created = plan.Created,
                CreatedTitle = plan.Created.ToPersianString(),
            };
        });

        return ApiResult<List<PricingPlanRowModel>>.Success([.. items]);
    }

    public async Task<ApiResult> Save(SavePricingPlanModel model)
    {
        await RequireAdmin();

        var title = model.Title?.Trim() ?? string.Empty;

        if (title.Length < 1 || title.Length > TitleMaxLength)
        {
            throw new UserException("عنوان پلن نامعتبر است!",
                $"Pricing plan title length must be 1..{TitleMaxLength}: '{title}'");
        }

        var description = model.Description?.Trim() ?? string.Empty;

        if (description.Length > DescriptionMaxLength)
        {
            throw new UserException("توضیحات پلن بیش از حد طولانی است!",
                $"Pricing plan description length must be at most {DescriptionMaxLength}: {description.Length}");
        }

        var code = model.CalculatorCode ?? string.Empty;

        if (string.IsNullOrWhiteSpace(code))
        {
            throw new UserException("کد محاسبه‌گر پلن خالی است!",
                "A pricing plan must carry a calculator script (Docs/29).");
        }

        // the save-time compile of Docs/29: a broken script is refused here,
        // and the uncached one-off compile never touches the live per-plan calculators
        Calculator.Value.ValidateScript(code);

        EnsureAxisPairs(model);
        EnsureFirstAuthDeadline(model);
        var realm_ids = await EnsureRealms(model);

        PricingPlanEntity plan;

        if (model.Id is int id)
        {
            plan = await Plans.GetById(id)
                  ?? throw new UserException("پلن پیدا نشد!", $"Pricing plan not found: id={id}");

            // name and group are create-only (Docs/33): the request fields are ignored
            plan.Title = title;
            plan.Description = description;
            plan.CalculatorCode = code;
            plan.Active = model.Active;
            plan.StartsOnFirstAuth = model.StartsOnFirstAuth;
            plan.ActivationDeadlineDays = model.ActivationDeadlineDays;
            plan.DaysBase = model.DaysBase;
            plan.DaysCeiling = model.DaysCeiling;
            plan.TrafficBase = model.TrafficBase;
            plan.TrafficCeiling = model.TrafficCeiling;
            plan.ConnectionsBase = model.ConnectionsBase;
            plan.ConnectionsCeiling = model.ConnectionsCeiling;
            plan.BandwidthBase = model.BandwidthBase;
            plan.BandwidthCeiling = model.BandwidthCeiling;
        }
        else
        {
            var name = model.Name?.Trim().ToLowerInvariant() ?? string.Empty;

            if (!NamePattern.IsMatch(name))
            {
                throw new UserException("شناسه پلن نامعتبر است!",
                    $"Pricing plan name must match {NamePattern}: '{name}'");
            }

            if (model.GroupId is not int group_id)
            {
                throw new UserException("گروه قیمت پیدا نشد!",
                    "A new pricing plan needs the id of an existing user group.");
            }

            var group = await Groups.Value.GetById(group_id)
                      ?? throw new UserException("گروه قیمت پیدا نشد!", $"User group not found: id={group_id}");

            // UQ_PricingPlan_GroupName would surface as a raw database error
            if ((await Plans.GetAll()).Any(other => other.GroupId == group.Id && other.Name == name))
            {
                throw new UserException("این شناسه پلن در گروه قبلا استفاده شده است!",
                    $"Duplicate pricing plan name in group: group={group.Code}, name={name}", 409);
            }

            plan = new PricingPlanEntity
            {
                GroupId = group.Id,
                Name = name,
                Title = title,
                Description = description,
                CalculatorCode = code,
                Active = model.Active,
                StartsOnFirstAuth = model.StartsOnFirstAuth,
                ActivationDeadlineDays = model.ActivationDeadlineDays,
                DaysBase = model.DaysBase,
                DaysCeiling = model.DaysCeiling,
                TrafficBase = model.TrafficBase,
                TrafficCeiling = model.TrafficCeiling,
                ConnectionsBase = model.ConnectionsBase,
                ConnectionsCeiling = model.ConnectionsCeiling,
                BandwidthBase = model.BandwidthBase,
                BandwidthCeiling = model.BandwidthCeiling,
            };
        }

        await Plans.DbContext.BeginTransactionAsync();

        try
        {
            await Plans.Save(plan);
            await Plans.ReplaceRealms(plan.Id, realm_ids);

            await Plans.DbContext.CommitAsync();
        }
        catch
        {
            await Plans.DbContext.RollbackAsync();
            throw;
        }

        return model.Id is null
            ? ApiResult.Success("پلن ساخته شد.")
            : ApiResult.Success("پلن ذخیره شد.");
    }

    public async Task<ApiResult> Delete(int id)
    {
        await RequireAdmin();

        var plan = await Plans.GetById(id)
                 ?? throw new UserException("پلن پیدا نشد!", $"Pricing plan not found: id={id}");

        if (plan.Name == PricingPlanEntity.WebsiteName)
        {
            throw new UserException("پلن وب‌سایت قابل حذف نیست!",
                "The seeded website plan cannot be deleted (Docs/33).");
        }

        // Invoice.PlanId has no FK: without this check the quoted plan id of
        // settled invoices would dangle (Docs/33)
        if (await Plans.AnyInvoice(id))
        {
            throw new UserException("این پلن در فاکتورها استفاده شده و قابل حذف نیست! به‌جای حذف، آن را غیرفعال کنید.",
                $"Pricing plan is quoted by invoices: id={id}");
        }

        await Plans.DbContext.BeginTransactionAsync();

        try
        {
            // the realm rows go first, so FK_PricingPlanRealm_PlanId never
            // surfaces as a raw database error
            await Plans.ReplaceRealms(id, []);
            await Plans.Delete(plan);

            await Plans.DbContext.CommitAsync();
        }
        catch
        {
            await Plans.DbContext.RollbackAsync();
            throw;
        }

        return ApiResult.Success("پلن حذف شد.");
    }

    public async Task<ApiResult<PlanQuote>> Test(TestPricingPlanModel model)
    {
        await RequireAdmin();

        var code = model.CalculatorCode ?? string.Empty;

        if (string.IsNullOrWhiteSpace(code))
        {
            throw new UserException("کد محاسبه‌گر پلن خالی است!",
                "A pricing plan must carry a calculator script (Docs/29).");
        }

        // the group is resolved like on save, so the script reads the code
        // of the group the form selected — a new plan has no row yet
        var group = model.GroupId is int group_id
            ? await Groups.Value.GetById(group_id)
              ?? throw new UserException("گروه قیمت پیدا نشد!", $"User group not found: id={group_id}")
            : throw new UserException("گروه قیمت پیدا نشد!",
                "The calculator test needs the id of an existing user group.");

        // the tested script is the draft of the editor's textarea, not the
        // plan's live calculator (Docs/33 D10): the one-off compile of
        // TestScript never touches the per-plan cache
        var quote = await Calculator.Value.TestScript(code, new PlanCalcInput
        {
            PlanId = model.PlanId ?? 0,
            GroupCode = group.Code,
            Users = model.Users,
            Days = model.Days,
            TrafficBytes = model.TrafficBytes,
            Bandwidth = model.Bandwidth,
            StateUsers = model.StateUsers,
            StateDays = model.StateDays,
            StateTrafficBytes = model.StateTrafficBytes,
            StateBandwidth = model.StateBandwidth,
        });

        return ApiResult<PlanQuote>.Success(quote);
    }

    /// <summary>
    /// The pair contract of <c>CK_PricingPlan_*</c>: both values or neither,
    /// a positive base, a multiple ceiling within the column bounds — plus
    /// <c>CK_PricingPlan_SomeAxis</c>: at least one axis set. The user
    /// message names the axis in Persian; the dev-only detail stays English
    /// (the two-level model of Docs/32).
    /// </summary>
    private static void EnsureAxisPairs(SavePricingPlanModel model)
    {
        EnsurePair(model.DaysBase, model.DaysCeiling, MaxDaysCeiling, "روزهای", "Days");
        EnsurePair(model.TrafficBase, model.TrafficCeiling, long.MaxValue, "ترافیک", "Traffic");
        EnsurePair(model.ConnectionsBase, model.ConnectionsCeiling, MaxByteCeiling, "اتصال‌های", "Connections");
        EnsurePair(model.BandwidthBase, model.BandwidthCeiling, MaxByteCeiling, "پهنای‌باند", "Bandwidth");

        if (model.DaysBase is null && model.TrafficBase is null
            && model.ConnectionsBase is null && model.BandwidthBase is null)
        {
            throw new UserException("پلن باید حداقل یک محور قیمت‌گذاری داشته باشد!",
                "At least one axis pair of the pricing plan must be set (CK_PricingPlan_SomeAxis).");
        }
    }

    private static void EnsurePair(int? @base, int? ceiling, int max_ceiling, string axis_title, string axis_name)
    {
        if (@base is null && ceiling is null) return;

        if (@base is null || ceiling is null
            || @base < 1 || ceiling < @base
            || ceiling % @base != 0
            || ceiling > max_ceiling)
        {
            throw new UserException($"محدودهٔ {axis_title} پلن نامعتبر است!",
                $"Invalid {axis_name} axis pair: base={@base}, ceiling={ceiling}, max ceiling={max_ceiling} (Docs/33).");
        }
    }

    private static void EnsurePair(long? @base, long? ceiling, long max_ceiling, string axis_title, string axis_name)
    {
        if (@base is null && ceiling is null) return;

        if (@base is null || ceiling is null
            || @base < 1 || ceiling < @base
            || ceiling % @base != 0
            || ceiling > max_ceiling)
        {
            throw new UserException($"محدودهٔ {axis_title} پلن نامعتبر است!",
                $"Invalid {axis_name} axis pair: base={@base}, ceiling={ceiling} (Docs/33).");
        }
    }

    /// <summary>
    /// Docs/39 D2: the friendly twin of <c>CK_PricingPlan_FirstAuth</c> — a
    /// first-auth plan carries an activation deadline of 1..365 days. The
    /// message names the rule; the table's CHECK stays the backstop.
    /// </summary>
    private static void EnsureFirstAuthDeadline(SavePricingPlanModel model)
    {
        if (!model.StartsOnFirstAuth) return;

        if (model.ActivationDeadlineDays is not short days || days < 1 || days > 365)
        {
            throw new UserException("پلن «شروع با اولین اتصال» باید مهلت فعال‌سازی بین ۱ تا ۳۶۵ روز داشته باشد!",
                $"A first-auth plan needs an activation deadline of 1..365 days (Docs/39 D2): {model.ActivationDeadlineDays}");
        }
    }

    private async Task<List<int>> EnsureRealms(SavePricingPlanModel model)
    {
        var realm_ids = (model.RealmIds ?? []).Distinct().ToList();

        if (realm_ids.Count == 0)
        {
            return realm_ids;
        }

        var found = await Realms.Value.GetByIds(realm_ids);

        if (found.Count != realm_ids.Count)
        {
            throw new UserException("قلمرو انتخابی پلن پیدا نشد!",
                $"Unknown realm id in the plan's realm set: requested={realm_ids.Count}, found={found.Count}");
        }

        return realm_ids;
    }

    private async Task RequireAdmin()
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("این عملیات فقط برای ادمین مجاز است!",
                $"Pricing plan admin required: actor={actor.Username}", 403);
        }
    }
}
