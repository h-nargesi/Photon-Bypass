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

    private static PlanCalcInput Input(int users, long traffic) => new()
    {
        PlanId = 1,
        GroupCode = "website",
        Users = users,
        TrafficBytes = traffic,
    };
}
