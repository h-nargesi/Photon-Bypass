using PhotonBypass.Domain.Plan;
public class SysGroupTraffic : IPlanCalculator
{
    private const long Traffic_40GB = 40L * 1024 * 1024 * 1024;
    private const int DaysCeiling = 180;
    public PlanQuote Compute(PlanCalcInput input)
    {
        var packages = Package(input.TrafficBytes ?? Traffic_40GB);
        return new PlanQuote
        {
            Price = Price(packages) * 1000,
            Connections = 6,
            Days = checked((short)Days(packages)),
            TrafficBytes = packages * Traffic_40GB,
            Bandwidth = 16,
            BandwidthBurst = null,
        };
    }
    private static int Price(int packages) => 30 + packages * 90;
    private static int Days(int packages)
    {
        var monthes = 2 + (packages + 1) / 2;
        return Math.Min(monthes * 30, DaysCeiling);
    }
    private static int Package(long traffic) => (int)Math.Ceiling(traffic / (double)Traffic_40GB);
}
