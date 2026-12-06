using FluentAssertions;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// The admin plan catalog (Docs/33): the save-time contract — axis pairs,
/// script compile, realm set — and the delete guards (the website plan, the
/// invoiced plan, the realm rows cleared with the plan), plus the calculator
/// tester of the editor (D10: the draft script, uncached). Several active
/// plans per group are deliberately allowed: the purchase picker that makes
/// them selectable is the open slice (Docs/12).
/// </summary>
public class PricingPlanApplicationTest : UnitLevelServiceInitializer
{
    /// <summary>Realm ids of the mock catalog (<c>Data/Local/realms.json</c>).</summary>
    private const int HomeRealm = 1;

    private const int AwayRealm = 3;

    [Fact]
    public async Task Save_NewPlan_LandsInTheCatalogWithItsRealmSet()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);

        var result = await provider.GetRequiredService<IPricingPlanApplication>()
            .Save(Create(name: "alpha", realm_ids: [HomeRealm, AwayRealm]));

        result.Code.Should().Be(200);

        var plan = plans.Data.Single(plan => plan.Name == "alpha");

        plan.GroupId.Should().Be(1);
        plan.Title.Should().Be("پایه");
        plan.Active.Should().BeTrue();
        plan.ConnectionsBase.Should().Be((byte)1);
        plan.ConnectionsCeiling.Should().Be((byte)8);
        plans.Realms[plan.Id].Should().BeEquivalentTo([HomeRealm, AwayRealm]);
    }

    [Fact]
    public async Task GetList_CarriesTheGroupAndTheRealmSet()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);

        await provider.GetRequiredService<IPricingPlanApplication>()
            .Save(Create(name: "listed", realm_ids: [HomeRealm]));

        var rows = (await provider.GetRequiredService<IPricingPlanApplication>().GetList()).Data!;

        var row = rows.Single(row => row.Name == "listed");

        row.GroupCode.Should().Be("website");
        row.GroupTitle.Should().Be("وب سایت");
        row.IsSystem.Should().BeFalse();
        row.CalculatorCode.Should().Be(WebsitePlanCalculator.Source);
        row.RealmIds.Should().BeEquivalentTo([HomeRealm]);

        rows.Single(row => row.Name == PricingPlanEntity.WebsiteName).IsSystem.Should().BeTrue();
    }

    [Fact]
    public async Task Save_SecondActivePlanOfTheSameGroup_IsAllowed()
    {
        // no single-active guard (Docs/33): the picker session builds on
        // multiple active plans; until it lands such a group refuses
        // purchases with the existing «پلن خرید مشخص نشده است!»
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);
        var application = provider.GetRequiredService<IPricingPlanApplication>();

        await application.Save(Create(name: "first"));
        await application.Save(Create(name: "second"));

        plans.Data.Where(plan => plan.GroupId == 1 && plan.Active)
            .Select(plan => plan.Name)
            .Should().BeEquivalentTo(["website", "first", "second"]);
    }

    [Fact]
    public async Task Save_BrokenScript_IsRefusedAndNothingIsSaved()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);

        var model = Create(name: "broken");
        model.CalculatorCode = "this is not valid c#";

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(model));

        error.UserMessage.Should().Be("کد محاسبه‌گر پلن کامپایل نشد!");
        plans.Data.Should().NotContain(plan => plan.Name == "broken");
    }

    [Fact]
    public async Task Save_EmptyScript_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var model = Create(name: "empty");
        model.CalculatorCode = "   ";

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(model));

        error.UserMessage.Should().Be("کد محاسبه‌گر پلن خالی است!");
    }

    [Fact]
    public async Task Save_NameOutsideThePattern_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(Create(name: "Basic!")));

        error.UserMessage.Should().Be("شناسه پلن نامعتبر است!");
    }

    [Fact]
    public async Task Save_DuplicateNameInTheGroup_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        // the mock catalog already carries the seeded website plan of group 1
        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(Create(name: PricingPlanEntity.WebsiteName)));

        error.UserMessage.Should().Be("این شناسه پلن در گروه قبلا استفاده شده است!");
        error.HttpCode.Should().Be(409);
    }

    [Fact]
    public async Task Save_MissingGroup_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(Create(name: "orphan", group_id: 990)));

        error.UserMessage.Should().Be("گروه قیمت پیدا نشد!");
    }

    public static TheoryData<int?, int?, string> BrokenAxisPairs => new()
    {
        // a half pair is invalid: the table keeps base and ceiling together
        { 30, null, "محدودهٔ روزهای پلن نامعتبر است!" },
        // the ceiling must be a multiple of the base
        { 30, 100, "محدودهٔ روزهای پلن نامعتبر است!" },
        // TimeLimitInDays is SMALLINT
        { 30, 32790, "محدودهٔ روزهای پلن نامعتبر است!" },
    };

    [Theory]
    [MemberData(nameof(BrokenAxisPairs))]
    public async Task Save_BrokenDaysPair_IsRefused(int? days_base, int? days_ceiling, string message)
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var refused = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>()
                .Save(Create(name: "bad-days", days_base: days_base, days_ceiling: days_ceiling)));

        refused.UserMessage.Should().Be(message);
    }

    [Fact]
    public async Task Save_WithoutAnyAxis_IsRefused()
    {
        // CK_PricingPlan_SomeAxis: a plan without a single axis pair is not
        // purchasable — there is nothing for the calculator to constrain
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var model = Create(name: "no-axis", days_base: null, days_ceiling: null);
        model.ConnectionsBase = null;
        model.ConnectionsCeiling = null;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(model));

        error.UserMessage.Should().Be("پلن باید حداقل یک محور قیمت‌گذاری داشته باشد!");
    }

    [Fact]
    public async Task Save_BandwidthAboveTheColumnBound_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var model = Create(name: "bad-bandwidth");
        model.ConnectionsBase = null;
        model.ConnectionsCeiling = null;
        model.BandwidthBase = 10;
        model.BandwidthCeiling = 300;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(model));

        error.UserMessage.Should().Be("محدودهٔ پهنای‌باند پلن نامعتبر است!");
    }

    [Fact]
    public async Task Save_UnknownRealm_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(Create(name: "bad-realm", realm_ids: [99_099])));

        error.UserMessage.Should().Be("قلمرو انتخابی پلن پیدا نشد!");
    }

    [Fact]
    public async Task Save_Edit_ChangesTheEditableColumnsAndKeepsNameAndGroup()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);
        var application = provider.GetRequiredService<IPricingPlanApplication>();

        await application.Save(Create(name: "editable", realm_ids: [HomeRealm]));

        var created = plans.Data.Single(plan => plan.Name == "editable");

        var edit = new SavePricingPlanModel
        {
            Id = created.Id,
            // name and group are create-only: both fields are ignored on edit
            GroupId = 990,
            Name = "renamed",
            Title = "ویرایش‌شده",
            Description = "توضیح",
            CalculatorCode = WebsitePlanCalculator.Source,
            Active = false,
            DaysBase = 30,
            DaysCeiling = 90,
            RealmIds = [AwayRealm],
        };

        (await application.Save(edit)).Code.Should().Be(200);

        created.Name.Should().Be("editable");
        created.GroupId.Should().Be(1);
        created.Title.Should().Be("ویرایش‌شده");
        created.Description.Should().Be("توضیح");
        created.Active.Should().BeFalse();
        created.DaysBase.Should().Be(30);
        created.DaysCeiling.Should().Be(90);
        plans.Realms[created.Id].Should().BeEquivalentTo([AwayRealm]);
    }

    [Fact]
    public async Task Save_MissingPlan_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var model = Create(name: "irrelevant");
        model.Id = 99_099;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(model));

        error.UserMessage.Should().Be("پلن پیدا نشد!");
    }

    [Fact]
    public async Task Save_WithoutAdminRole_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        // User4 is a plain user: defense in depth behind the Admin policy
        provider.GetRequiredService<IJobContext>().InjectJobContext(4, "User4", "User4");

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Save(Create(name: "forbidden")));

        error.UserMessage.Should().Be("این عملیات فقط برای ادمین مجاز است!");
        error.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task Delete_WebsitePlan_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);

        var website = plans.Data.Single(plan => plan.Name == PricingPlanEntity.WebsiteName);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Delete(website.Id));

        error.UserMessage.Should().Be("پلن وب‌سایت قابل حذف نیست!");
        plans.Data.Should().Contain(plan => plan.Id == website.Id);
    }

    [Fact]
    public async Task Delete_PlanQuotedByAnInvoice_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);
        var application = provider.GetRequiredService<IPricingPlanApplication>();

        await application.Save(Create(name: "invoiced"));
        var created = plans.Data.Single(plan => plan.Name == "invoiced");
        plans.Invoiced.Add(created.Id);

        var error = await Assert.ThrowsAsync<UserException>(() => application.Delete(created.Id));

        error.UserMessage.Should().Be("این پلن در فاکتورها استفاده شده و قابل حذف نیست! به‌جای حذف، آن را غیرفعال کنید.");
        plans.Data.Should().Contain(plan => plan.Id == created.Id);
    }

    [Fact]
    public async Task Delete_CleanPlan_RemovesThePlanAndItsRealmRows()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        AsAdmin(provider);
        var application = provider.GetRequiredService<IPricingPlanApplication>();

        await application.Save(Create(name: "removable", realm_ids: [HomeRealm, AwayRealm]));
        var created = plans.Data.Single(plan => plan.Name == "removable");

        (await application.Delete(created.Id)).Code.Should().Be(200);

        plans.Data.Should().NotContain(plan => plan.Id == created.Id);
        plans.Realms.Should().NotContainKey(created.Id);
    }

    [Fact]
    public async Task Delete_MissingPlan_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>().Delete(99_099));

        error.UserMessage.Should().Be("پلن پیدا نشد!");
    }

    /// <summary>Reads the group code, so the test pins what the script received from the form's group.</summary>
    private const string GroupEchoScript = """
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                return new PlanQuote
                {
                    Price = input.GroupCode == "website" ? 5 : 999,
                    Days = (short?)(input.Days ?? 30),
                    Connections = (byte?)(input.Users ?? 1),
                    TrafficBytes = input.TrafficBytes,
                    Bandwidth = null,
                    BandwidthBurst = null,
                };
            }
        }
        """;

    [Fact]
    public async Task Test_QuotesTheDraftScriptWithTheGroupsCode()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var quote = (await provider.GetRequiredService<IPricingPlanApplication>()
            .Test(new TestPricingPlanModel
            {
                CalculatorCode = GroupEchoScript,
                GroupId = 1,
                PlanId = 5,
                Users = 2,
                Days = 45,
                TrafficBytes = 25L * 1073741824,
            })).Data!;

        // the group code is resolved from the form's group, a new plan has no row yet
        quote.Price.Should().Be(5);
        quote.Days.Should().Be((short)45);
        quote.Connections.Should().Be((byte)2);
        quote.TrafficBytes.Should().Be(25L * 1073741824);
        quote.Bandwidth.Should().BeNull();
        quote.PlanId.Should().Be(5);
    }

    [Fact]
    public async Task Test_EmptyCodeOrUnknownGroup_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var application = provider.GetRequiredService<IPricingPlanApplication>();

        AsAdmin(provider);

        (await Assert.ThrowsAsync<UserException>(() =>
                application.Test(new TestPricingPlanModel { GroupId = 1, CalculatorCode = " " })))
            .UserMessage.Should().Be("کد محاسبه‌گر پلن خالی است!");

        (await Assert.ThrowsAsync<UserException>(() =>
                application.Test(new TestPricingPlanModel { GroupId = 990, CalculatorCode = GroupEchoScript })))
            .UserMessage.Should().Be("گروه قیمت پیدا نشد!");
    }

    [Fact]
    public async Task Test_WithoutAdminRole_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        // User4 is a plain user: defense in depth behind the Admin policy
        provider.GetRequiredService<IJobContext>().InjectJobContext(4, "User4", "User4");

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IPricingPlanApplication>()
                .Test(new TestPricingPlanModel { GroupId = 1, CalculatorCode = GroupEchoScript }));

        error.UserMessage.Should().Be("این عملیات فقط برای ادمین مجاز است!");
        error.HttpCode.Should().Be(403);
    }

    private static SavePricingPlanModel Create(
        string name,
        int group_id = 1,
        List<int>? realm_ids = null,
        int? days_base = null,
        int? days_ceiling = null)
    {
        return new SavePricingPlanModel
        {
            GroupId = group_id,
            Name = name,
            Title = "پایه",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            Active = true,
            DaysBase = days_base,
            DaysCeiling = days_ceiling,
            ConnectionsBase = days_base is null && days_ceiling is null ? (byte)1 : null,
            ConnectionsCeiling = days_base is null && days_ceiling is null ? (byte)8 : null,
            RealmIds = realm_ids ?? [],
        };
    }

    private static void AsAdmin(IServiceProvider provider)
    {
        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;
        provider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User99");
    }
}
