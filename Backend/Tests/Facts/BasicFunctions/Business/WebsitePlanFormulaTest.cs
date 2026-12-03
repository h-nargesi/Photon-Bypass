using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.BasicFunctions.Business;

/// <summary>
/// The day count of the website calculator over the sold traffic and
/// connection range — the table of the retired <c>RenewalValidation</c>,
/// now read from the calculator that owns the formula (Docs/29).
/// </summary>
public class WebsitePlanFormulaTest : UnitLevelServiceInitializer
{
    public static TheoryData<byte, int, int> Points => new()
    {
        // users, traffic in GB, days
        { 1, 25, 3 * 30 },
        { 1, 50, 4 * 30 },
        { 1, 75, 5 * 30 },
        { 1, 100, 6 * 30 },
        { 1, 150, 8 * 30 },
        { 1, 200, 10 * 30 },
        { 1, 300, 14 * 30 },

        { 2, 25, 3 * 30 - 20 },
        { 2, 50, 4 * 30 - 20 },
        { 2, 75, 5 * 30 - 20 },
        { 2, 100, 6 * 30 - 20 },
        { 2, 150, 8 * 30 - 20 },
        { 2, 200, 10 * 30 - 20 },
        { 2, 300, 14 * 30 - 20 },

        { 3, 25, 3 * 30 - 30 },
        { 3, 50, 4 * 30 - 30 },
        { 3, 75, 5 * 30 - 30 },
        { 3, 100, 6 * 30 - 30 },
        { 3, 150, 8 * 30 - 30 },
        { 3, 200, 10 * 30 - 30 },
        { 3, 300, 14 * 30 - 30 },

        { 4, 25, 3 * 30 - 35 },
        { 4, 50, 4 * 30 - 35 },
        { 4, 75, 5 * 30 - 35 },
        { 4, 100, 6 * 30 - 35 },
        { 4, 150, 8 * 30 - 35 },
        { 4, 200, 10 * 30 - 35 },
        { 4, 300, 14 * 30 - 35 },

        { 5, 25, 3 * 30 - 40 },
        { 5, 50, 4 * 30 - 40 },
        { 5, 75, 5 * 30 - 40 },
        { 5, 100, 6 * 30 - 40 },
        { 5, 150, 8 * 30 - 40 },
        { 5, 200, 10 * 30 - 40 },
        { 5, 300, 14 * 30 - 40 },

        { 6, 25, 3 * 30 - 45 },
        { 6, 50, 4 * 30 - 45 },
        { 6, 75, 5 * 30 - 45 },
        { 6, 100, 6 * 30 - 45 },
        { 6, 150, 8 * 30 - 45 },
        { 6, 200, 10 * 30 - 45 },
        { 6, 300, 14 * 30 - 45 },

        // the top of the sold connection range (PricingPlan.sql: ceiling 8)
        { 7, 25, 3 * 30 - 50 },
        { 8, 25, 3 * 30 - 55 },
    };

    [Theory]
    [MemberData(nameof(Points))]
    public async Task Days_FollowTrafficAndUsers(byte users, int gigabytes, int days)
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var input = new PlanCalcInput
        {
            PlanId = 1,
            GroupCode = "website",
            Users = users,
            TrafficBytes = gigabytes * StaticValues.BytesInGigLong,
        };

        var quote = await calculator.CalculatePackage(1, WebsitePlanCalculator.Source, input);

        Assert.Equal((short)days, quote.Days);
        Assert.Equal((byte?)users, quote.Connections);
        Assert.Equal(gigabytes * StaticValues.BytesInGigLong, quote.TrafficBytes);
    }
}
