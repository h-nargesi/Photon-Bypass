using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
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
        Assert.Equal(first.Price, second.Price);
    }

    [Fact]
    public async Task CalculatePackage_MissingKeyIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var broken = """
            public class Calculator {
                public static string Compute(string json) { return "{\"price\":1}"; }
            }
            """;

        await Assert.ThrowsAnyAsync<Exception>(() =>
            calculator.CalculatePackage(9, broken, Input(1, 25L * 1073741824)));
    }

    private static PlanCalcInput Input(int users, long traffic) => new()
    {
        PlanId = 1,
        GroupCode = "website",
        Users = users,
        TrafficBytes = traffic,
    };
}
