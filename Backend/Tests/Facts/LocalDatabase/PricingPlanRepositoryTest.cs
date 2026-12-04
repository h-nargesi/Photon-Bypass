using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-SQL test of the plan catalog the quote path reads (Docs/29): the
/// realm filter in SQL, the script only on the quoted plan, and the CHECK
/// constraints that keep a plan payable.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class PricingPlanRepositoryTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "PlanCatalog";

    [Fact]
    public async Task QuotePath_ReadsTheScriptOnlyForTheQuotedPlan_WithItsGroupCode()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var plans = scope.ServiceProvider.GetRequiredService<IPricingPlanRepository>();
        var groups = scope.ServiceProvider.GetRequiredService<IUserGroupRepository>();
        var realms = scope.ServiceProvider.GetRequiredService<IRealmRepository>();

        var website = (await groups.GetByCode(UserGroupEntity.WebsiteCode))!;
        var home = new RealmEntity { Name = "PlanHome" };
        var away = new RealmEntity { Name = "PlanAway" };

        await realms.Save([home, away]);

        // Unicode survives the round trip: a Persian comment inside a script
        var home_only = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = "home-only",
            Title = "فقط سرور اصلی",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source + "\n// توضیح فارسی",
            ConnectionsBase = 1,
            ConnectionsCeiling = 8,
        };

        var retired = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = "retired",
            Title = "بایگانی",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            DaysBase = 30,
            DaysCeiling = 360,
            Active = false,
        };

        await plans.Save([home_only, retired]);

        var connection = scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;

        await connection.ExecuteAsync("insert into PricingPlanRealm (PlanId, RealmId) values (@plan, @realm)",
            new { plan = home_only.Id, realm = home.Id });

        // the list carries no script and honours the realm: the realm-bound
        // plan is offered on its realm only, the realm-less seed everywhere,
        // the inactive plan nowhere
        var home_realm_plans = await plans.GetForPurchase(website.Id, home.Id);
        home_realm_plans.Select(plan => plan.Name).Should().BeEquivalentTo(["website", "home-only"]);
        (await plans.GetForPurchase(website.Id, away.Id)).Select(plan => plan.Name).Should().BeEquivalentTo(["website"]);
        (await plans.GetForPurchase(website.Id, null)).Select(plan => plan.Name).Should().BeEquivalentTo(["website", "home-only"]);

        // the list rides the axis bounds along (Docs/34 D2) so the form can
        // build its menus: the seed constrains traffic and connections and
        // leaves days open; the realm-bound plan constrains connections only
        var seed_choice = home_realm_plans.Single(plan => plan.Name == PricingPlanEntity.WebsiteName);
        seed_choice.TrafficBase.Should().Be(25L * PhotonBypass.StaticValues.BytesInGigLong);
        seed_choice.TrafficCeiling.Should().Be(300L * PhotonBypass.StaticValues.BytesInGigLong);
        seed_choice.ConnectionsBase.Should().Be(1);
        seed_choice.ConnectionsCeiling.Should().Be(8);
        seed_choice.DaysBase.Should().BeNull();
        seed_choice.DaysCeiling.Should().BeNull();
        seed_choice.BandwidthBase.Should().BeNull();
        seed_choice.BandwidthCeiling.Should().BeNull();

        var home_only_choice = home_realm_plans.Single(plan => plan.Name == "home-only");
        home_only_choice.ConnectionsBase.Should().Be(1);
        home_only_choice.ConnectionsCeiling.Should().Be(8);
        home_only_choice.TrafficBase.Should().BeNull();
        home_only_choice.TrafficCeiling.Should().BeNull();

        var quoted = (await plans.GetForQuote(home_only.Id))!;

        quoted.Name.Should().Be("home-only");
        quoted.GroupCode.Should().Be(UserGroupEntity.WebsiteCode);
        Normalize(quoted.CalculatorCode).Should().Be(Normalize(WebsitePlanCalculator.Source) + "\n// توضیح فارسی");

        var seed_id = (await plans.GetForPurchase(website.Id, null)).Single(plan => plan.Name == PricingPlanEntity.WebsiteName).Id;
        var seed = (await plans.GetForQuote(seed_id))!;

        seed.Name.Should().Be(PricingPlanEntity.WebsiteName);
        seed.GroupCode.Should().Be(UserGroupEntity.WebsiteCode);
        // the seed literal carries the indentation of the SQL file
        Normalize(seed.CalculatorCode).Should().Be(Normalize(WebsitePlanCalculator.Source));
        seed.ConnectionsCeiling.Should().Be(8);

        (await plans.GetForQuote(retired.Id)).Should().BeNull();
        (await plans.GetForQuote(99001)).Should().BeNull();
        (await plans.GetAll()).Select(plan => plan.Name).Should().Contain(["website", "home-only", "retired"]);
    }

    [Fact]
    public async Task Save_OutsideTheAxisRanges_IsRefusedByTheTable()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var plans = scope.ServiceProvider.GetRequiredService<IPricingPlanRepository>();
        var groups = scope.ServiceProvider.GetRequiredService<IUserGroupRepository>();

        var website = (await groups.GetByCode(UserGroupEntity.WebsiteCode))!;

        // the renewal columns are SMALLINT / TINYINT: a larger ceiling would
        // overflow at settlement, so the table refuses it up front. 32790 is a
        // multiple of the 30-day base, so only the range check can refuse it.
        var too_many_days = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = "days-overflow",
            Title = "t",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            DaysBase = 30,
            DaysCeiling = 32790,
        };

        var days_error = await Record.ExceptionAsync(() => plans.Save(too_many_days));

        days_error.Should().BeOfType<SqlException>().Which.Message.Should().Contain("CK_PricingPlan_AxisRanges");

        var too_much_bandwidth = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = "bandwidth-overflow",
            Title = "t",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            BandwidthBase = 10,
            BandwidthCeiling = 300,
        };

        var bandwidth_error = await Record.ExceptionAsync(() => plans.Save(too_much_bandwidth));

        bandwidth_error.Should().BeOfType<SqlException>().Which.Message.Should().Contain("CK_PricingPlan_AxisRanges");
    }

    /// <summary>Compares script text token-wise: the seed literal keeps the indentation of its SQL file.</summary>
    private static string Normalize(string code)
    {
        return string.Join('\n', code.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }
}
