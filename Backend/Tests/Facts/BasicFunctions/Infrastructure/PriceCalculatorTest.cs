using Microsoft.Extensions.Configuration;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.BasicFunctions.Infrastructure;

public class PriceCalculatorTest : UnitLevelServiceInitializer
{
    [Fact]
    public async Task CalculatePackage_CompilesTheWebsiteScriptOnce()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var first = await calculator.CalculatePackage(1, WebsitePlanCalculator.Source, Input(2, 50L * 1073741824));
        var second = await calculator.CalculatePackage(1, "this is not valid c#", Input(2, 50L * 1073741824));

        Assert.Equal(180, first.Price);
        Assert.Equal((short)100, first.Days);
        Assert.Equal(1, first.PlanId);
        Assert.Equal(first.Price, second.Price);
    }

    public static TheoryData<int?, int?, int, short, byte, long?> WebsiteFormulaPoints => new()
    {
        // users, traffic in GB, price, days, connections, traffic out
        { 4, 50, 200, 85, 4, 50L * 1073741824 },
        { 6, 50, 220, 75, 6, 50L * 1073741824 },
        { 1, 24, 70, 60, 1, 24L * 1073741824 },
        { 1, 25, 120, 90, 1, 25L * 1073741824 },
        { 1, null, 70, 60, 1, 0 },
        { null, 50, 170, 120, 1, 50L * 1073741824 },
    };

    [Theory]
    [MemberData(nameof(WebsiteFormulaPoints))]
    public async Task CalculatePackage_WebsiteFormula_AtTheBoundaries(
        int? users, int? gigabytes, int price, short days, byte connections, long? traffic)
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var traffic_bytes = gigabytes is int gigs ? gigs * 1073741824L : (long?)null;
        var input = new PlanCalcInput { PlanId = 1, Users = users, TrafficBytes = traffic_bytes };

        var quote = await calculator.CalculatePackage(1, WebsitePlanCalculator.Source, input);

        Assert.Equal(price, quote.Price);
        Assert.Equal(days, quote.Days);
        Assert.Equal(connections, quote.Connections);
        Assert.Equal(traffic, quote.TrafficBytes);
    }

    [Fact]
    public async Task CalculatePackage_ScriptExceptionPropagatesUnwrapped()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var input = new PlanCalcInput { PlanId = 1, Users = 300, TrafficBytes = 25L * 1073741824 };

        // 300 connections cannot be narrowed to the byte axis: the script's
        // checked((byte)users) throws instead of truncating and the host does not wrap it
        await Assert.ThrowsAsync<OverflowException>(() =>
            calculator.CalculatePackage(1, WebsitePlanCalculator.Source, input));
    }

    [Fact]
    public async Task CalculatePackage_InvalidCodeIsACompileError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(9, "this is not valid c#", Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن کامپایل نشد!", error.UserMessage);
    }

    [Fact]
    public async Task CalculatePackage_ClassWithoutTheContractIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        const string broken = """
            public class Calculator {
                public static string Compute(string json) { return "{}"; }
            }
            """;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(9, broken, Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن باید IPlanCalculator را پیاده کند!", error.UserMessage);
    }

    [Fact]
    public async Task CalculatePackage_MissingCalculatorClassIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        const string broken = "public class Other { }";

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(9, broken, Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن کلاس Calculator ندارد!", error.UserMessage);
    }

    [Fact]
    public async Task CalculatePackage_NullResultIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var returns_null = """
            using PhotonBypass.Domain.Plan;

            public class Calculator : IPlanCalculator
            {
                public PlanQuote Compute(PlanCalcInput input) { return null; }
            }
            """;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(9, returns_null, Input(1, 25L * 1073741824)));

        Assert.Equal("خروجی محاسبه‌گر پلن نامعتبر است!", error.UserMessage);
    }

    [Fact]
    public async Task CalculatePackage_MissingAxisIsACompileError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var broken = """
            using PhotonBypass.Domain.Plan;

            public class Calculator : IPlanCalculator
            {
                public PlanQuote Compute(PlanCalcInput input)
                {
                    return new PlanQuote { Price = 1, Connections = null, TrafficBytes = null, Bandwidth = null };
                }
            }
            """;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(9, broken, Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن کامپایل نشد!", error.UserMessage);
        Assert.Contains("CS9035", error.Message);
    }

    [Fact]
    public async Task CalculatePackage_NegativePriceIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var negative = """
            using PhotonBypass.Domain.Plan;

            public class Calculator : IPlanCalculator
            {
                public PlanQuote Compute(PlanCalcInput input)
                {
                    return new PlanQuote { Price = -1, Connections = null, Days = null, TrafficBytes = null, Bandwidth = null };
                }
            }
            """;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(9, negative, Input(1, 25L * 1073741824)));

        Assert.Equal("قیمت محاسبه‌گر نمی‌تواند منفی باشد!", error.UserMessage);
    }

    [Fact]
    public void WebsiteScript_SeedMirrorMatchesSource()
    {
        using var scope = App.Services.CreateScope();
        var configured = scope.ServiceProvider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]!;
        var sql = File.ReadAllLines(Path.Combine(LocalDatabaseInitializer.ResolveSqlDirectory(configured), "PricingPlan.sql"));

        var start = Array.FindIndex(sql, line => line.StartsWith("N'using PhotonBypass.Domain.Plan;"));
        Assert.True(start >= 0, "The seed literal was not found in PricingPlan.sql");

        var end = Array.FindIndex(sql, start, line => line == "',");
        Assert.True(end > start, "The seed literal is not closed in PricingPlan.sql");

        var seed = sql[start][2..] + Environment.NewLine + string.Join(Environment.NewLine, sql[(start + 1)..end]);

        Assert.Equal(Normalize(WebsitePlanCalculator.Source), Normalize(seed));
    }

    private static string Normalize(string code)
    {
        return string.Join('\n', code.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    private static PlanCalcInput Input(int users, long traffic) => new()
    {
        PlanId = 1,
        GroupCode = "website",
        Users = users,
        TrafficBytes = traffic,
    };
}
