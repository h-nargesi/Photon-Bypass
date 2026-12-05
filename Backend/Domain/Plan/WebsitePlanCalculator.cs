namespace PhotonBypass.Domain.Plan;

/// <summary>
/// The website group's calculator. Days follow the old traffic formula.
/// Price is the catalog formula that used to live on the default price row,
/// in Toman (Docs/35 money unit standard). A traffic axis the plan leaves
/// open comes back null (unlimited), never a zero-byte quota. The burst axis
/// is carried for the contract (Docs/37 D2) but the website plan has none:
/// null, like every pre-burst script's implicit value. The plan row is
/// created manually (the SQL seed is gone), and the one SQL copy — the
/// guarded refresh in <c>Database/LocalDatabase/PricingPlan.sql</c> — is
/// pinned to this source by <c>PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource</c>.
/// </summary>
public static class WebsitePlanCalculator
{
    public const string Source = """
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                var traffic = input.TrafficBytes;
                var users = input.Users ?? 1;
                var packages = traffic / 1073741824 / 25 ?? 0;

                return new PlanQuote
                {
                    Price = 60000 + users * 10000 + (int)packages * 50000,
                    Days = checked((short)(60 + (int)packages * 30 - 5 * Fine(users))),
                    TrafficBytes = traffic,
                    Connections = checked((byte)users),
                    Bandwidth = null,
                    BandwidthBurst = null,
                };
            }

            static int Fine(int users)
            {
                if (users <= 1) return 0;
                if (users >= 5) return users + 3;
                return (int)(4.5 * users - 3 - users * users / 2.0);
            }
        }
        """;
}
