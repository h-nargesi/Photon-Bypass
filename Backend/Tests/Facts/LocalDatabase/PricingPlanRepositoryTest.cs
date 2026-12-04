using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Tools;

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

        // The release script no longer seeds the 'website' row (removed with
        // 0cdfb4d — the plan is created manually, Docs/35), so this test owns
        // its row: the claims the seed used to satisfy moved here
        var website_plan = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = PricingPlanEntity.WebsiteName,
            Title = "ترافیکی",
            Description = "بسته ترافیک وب‌سایت",
            CalculatorCode = WebsitePlanCalculator.Source,
            TrafficBase = 25L * PhotonBypass.StaticValues.BytesInGigLong,
            TrafficCeiling = 300L * PhotonBypass.StaticValues.BytesInGigLong,
            ConnectionsBase = 1,
            ConnectionsCeiling = 8,
        };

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

        await plans.Save([website_plan, home_only, retired]);

        var connection = scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;

        await connection.ExecuteAsync("insert into PricingPlanRealm (PlanId, RealmId) values (@plan, @realm)",
            new { plan = home_only.Id, realm = home.Id });

        // the list carries no script and honours the realm: the realm-bound
        // plan is offered on its realm only, the realm-less row everywhere,
        // the inactive plan nowhere
        var home_realm_plans = await plans.GetForPurchase(website.Id, home.Id);
        home_realm_plans.Select(plan => plan.Name).Should().BeEquivalentTo(["website", "home-only"]);
        (await plans.GetForPurchase(website.Id, away.Id)).Select(plan => plan.Name).Should().BeEquivalentTo(["website"]);
        (await plans.GetForPurchase(website.Id, null)).Select(plan => plan.Name).Should().BeEquivalentTo(["website", "home-only"]);

        // the list rides the axis bounds along (Docs/34 D2) so the form can
        // build its menus: the realm-less row constrains traffic and
        // connections and leaves days open; the realm-bound plan constrains
        // connections only
        var website_choice = home_realm_plans.Single(plan => plan.Name == PricingPlanEntity.WebsiteName);
        website_choice.TrafficBase.Should().Be(25L * PhotonBypass.StaticValues.BytesInGigLong);
        website_choice.TrafficCeiling.Should().Be(300L * PhotonBypass.StaticValues.BytesInGigLong);
        website_choice.ConnectionsBase.Should().Be(1);
        website_choice.ConnectionsCeiling.Should().Be(8);
        website_choice.DaysBase.Should().BeNull();
        website_choice.DaysCeiling.Should().BeNull();
        website_choice.BandwidthBase.Should().BeNull();
        website_choice.BandwidthCeiling.Should().BeNull();

        var home_only_choice = home_realm_plans.Single(plan => plan.Name == "home-only");
        home_only_choice.ConnectionsBase.Should().Be(1);
        home_only_choice.ConnectionsCeiling.Should().Be(8);
        home_only_choice.TrafficBase.Should().BeNull();
        home_only_choice.TrafficCeiling.Should().BeNull();

        var quoted = (await plans.GetForQuote(home_only.Id))!;

        quoted.Name.Should().Be("home-only");
        quoted.GroupCode.Should().Be(UserGroupEntity.WebsiteCode);
        Normalize(quoted.CalculatorCode).Should().Be(Normalize(WebsitePlanCalculator.Source) + "\n// توضیح فارسی");

        var website_id = (await plans.GetForPurchase(website.Id, null)).Single(plan => plan.Name == PricingPlanEntity.WebsiteName).Id;
        var website_quoted = (await plans.GetForQuote(website_id))!;

        website_quoted.Name.Should().Be(PricingPlanEntity.WebsiteName);
        website_quoted.GroupCode.Should().Be(UserGroupEntity.WebsiteCode);
        // the script text survives the repository round trip unchanged
        Normalize(website_quoted.CalculatorCode).Should().Be(Normalize(WebsitePlanCalculator.Source));
        website_quoted.ConnectionsCeiling.Should().Be(8);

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

    [Fact]
    public async Task AdminCatalog_ReplacesTheRealmSetAtomically_AndReadsTheInvoiceGuard()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<IPricingPlanRepository>();
        var groups = provider.GetRequiredService<IUserGroupRepository>();
        var realms = provider.GetRequiredService<IRealmRepository>();

        var website = (await groups.GetByCode(UserGroupEntity.WebsiteCode))!;
        var suffix = Guid.NewGuid().ToString("N")[..10];

        var home = new RealmEntity { Name = "R" + suffix[..8] };
        var away = new RealmEntity { Name = "S" + suffix[..8] };

        await realms.Save([home, away]);

        var plan = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = "cat-" + suffix,
            Title = "کاتالوگ",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            ConnectionsBase = 1,
            ConnectionsCeiling = 8,
        };

        var other = new PricingPlanEntity
        {
            GroupId = website.Id,
            Name = "oth-" + suffix,
            Title = "دوم",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            DaysBase = 30,
            DaysCeiling = 90,
        };

        await plans.Save([plan, other]);

        PanelUserEntity? user = null;

        try
        {
            // the batch read answers only the asked plans; a plan without rows is missing
            (await plans.GetRealms([plan.Id, other.Id])).Should().BeEmpty();

            // whole-set replace: the duplicate realm id is dropped, not inserted twice
            await plans.ReplaceRealms(plan.Id, [home.Id, home.Id, away.Id]);

            (await plans.GetRealms([plan.Id, other.Id]))[plan.Id].Should().BeEquivalentTo([home.Id, away.Id]);
            (await plans.GetRealms([other.Id])).Should().BeEmpty();

            await plans.ReplaceRealms(plan.Id, [away.Id]);

            (await plans.GetRealms([plan.Id])).Should().BeEquivalentTo(new Dictionary<int, List<int>> { [plan.Id] = [away.Id] });

            // a replace inside a rolled-back transaction persists nothing
            await plans.DbContext.BeginTransactionAsync();
            await plans.ReplaceRealms(plan.Id, [home.Id]);
            await plans.DbContext.RollbackAsync();

            (await plans.GetRealms([plan.Id]))[plan.Id].Should().BeEquivalentTo([away.Id]);

            // the delete guard: Invoice.PlanId has no FK, so the check is the only guard
            (await plans.AnyInvoice(plan.Id)).Should().BeFalse();

            user = new PanelUserEntity
            {
                Username = "pl" + suffix,
                Password = PasswordHasher.Hash("password"),
                UserType = UserTypes.AllowSelfService,
            };

            await provider.GetRequiredService<IPanelUserRepository>().Save(user);

            var invoices = provider.GetRequiredService<IInvoiceRepository>();

            await invoices.Insert(new InvoiceEntity
            {
                Code = await invoices.GenerateNewInvoiceCode(),
                UserId = user.Id,
                Kind = InvoiceKind.Plan,
                Title = "T-plan-crud",
                TotalPrice = 100,
                WalletDeduction = 0,
                Payable = 100,
                Status = BalanceStatus.Pending,
                PlanId = plan.Id,
            });

            (await plans.AnyInvoice(plan.Id)).Should().BeTrue();
            (await plans.AnyInvoice(other.Id)).Should().BeFalse();

            // a plan whose realm rows still exist cannot be deleted — the
            // un-cascaded FK_PricingPlanRealm_PlanId refuses it — so the
            // admin delete clears the set first
            await plans.ReplaceRealms(other.Id, [home.Id]);
            (await plans.GetRealms([other.Id]))[other.Id].Should().BeEquivalentTo([home.Id]);

            await plans.ReplaceRealms(other.Id, []);
            await plans.Delete(other);

            (await plans.GetById(other.Id)).Should().BeNull();
            (await plans.GetById(plan.Id)).Should().NotBeNull();
        }
        finally
        {
            // the class's scenario catalog is shared by every test method:
            // this one's rows go away in FK order, so the exact-set
            // assertion of QuotePath keeps holding whatever runs after
            try
            {
                // a failure between Begin and Rollback leaves the connection
                // inside a doomed transaction; close it before the cleanup
                await plans.DbContext.RollbackAsync();
            }
            catch
            {
                // no transaction was open — nothing to undo
            }

            var connection = provider.GetRequiredService<LocalDbContext>().Connection;
            var plan_ids = new[] { plan.Id, other.Id };

            await connection.ExecuteAsync("DELETE FROM Invoice WHERE PlanId IN @ids", new { ids = plan_ids });
            await connection.ExecuteAsync("DELETE FROM PricingPlanRealm WHERE PlanId IN @ids", new { ids = plan_ids });
            await connection.ExecuteAsync("DELETE FROM PricingPlan WHERE Id IN @ids", new { ids = plan_ids });
            await connection.ExecuteAsync("DELETE FROM Realm WHERE Id IN @ids", new { ids = new[] { home.Id, away.Id } });

            if (user != null)
            {
                await connection.ExecuteAsync("DELETE FROM PanelUser WHERE Id = @id", new { id = user.Id });
            }
        }
    }

    /// <summary>Compares script text token-wise: the seed literal keeps the indentation of its SQL file.</summary>
    private static string Normalize(string code)
    {
        return string.Join('\n', code.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }
}
