using PhotonBypass.Domain.Plan;
public class SysGroupBandwidth : IPlanCalculator
{
    public PlanQuote Compute(PlanCalcInput input)
    {
        var monthes = Monthes(input.Days ?? 30);
        var package = Package(input.Bandwidth ?? 8);
        var users = input.Users ?? 1;
        return new PlanQuote
        {
            Price = Price(users, monthes, package) * 1000,
            Connections = checked((byte)users),
            Days = checked((short)(30 * monthes)),
            TrafficBytes = null,
            Bandwidth = 8 * package,
            BandwidthBurst = null,
        };
    }
    private static int Price(int users, int monthes, int package) => 500 * users * monthes * package;
    private static int Monthes(int days) => (int)Math.Ceiling(days / 30.0);
    private static int Package(int bandwith) => (int)Math.Ceiling(bandwith / 8.0);
}
