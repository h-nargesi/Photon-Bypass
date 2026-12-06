using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Test.Facts.BasicFunctions.Business;

public class RenewalBusinessTest
{
    [Fact]
    public void GetPlanTitle_LimitedPlan_ListsEverySetAxis()
    {
        var renewal = new RenewalEntity
        {
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 90,
            SimultaneousUser = 2,
        };

        Assert.Equal("25 گیگی و 90 روزه و 2 کاربره", renewal.GetPlanTitle());
    }

    [Fact]
    public void GetPlanTitle_UnlimitedConnections_SaysSo()
    {
        // NULL on the renewal is an unlimited connection count since Docs/29
        var renewal = new RenewalEntity
        {
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 90,
            SimultaneousUser = null,
        };

        Assert.Equal("25 گیگی و 90 روزه و اتصال نامحدود", renewal.GetPlanTitle());
    }

    [Fact]
    public void GetPlanTitle_UnlimitedTimeAndTraffic_ConnectionsOnly()
    {
        var renewal = new RenewalEntity { SimultaneousUser = 1 };

        Assert.Equal("1 کاربره", renewal.GetPlanTitle());
    }

    [Fact]
    public void GetPlanTitle_FirstAuth_AppendsTheLifecycleSuffix()
    {
        // Docs/39 D12: every plan title carries the lifecycle flag
        var renewal = new RenewalEntity
        {
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
            SimultaneousUser = 2,
            FirstAuth = true,
        };

        Assert.Equal("25 گیگی و 30 روزه و 2 کاربره (شروع با اولین اتصال)", renewal.GetPlanTitle());
    }

    [Theory]
    [InlineData(25 * 1073741824L, 25d)]
    [InlineData(null, null)]
    public void GetTrafficLimitInGig_RoundsToTwoDecimals(long? bytes, double? gigabytes)
    {
        var renewal = new RenewalEntity { TrafficLimit = bytes };

        Assert.Equal(gigabytes, renewal.GetTrafficLimitInGig());
    }
}
