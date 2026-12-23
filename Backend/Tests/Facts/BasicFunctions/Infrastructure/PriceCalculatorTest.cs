using Microsoft.Extensions.Configuration;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.BasicFunctions.Infrastructure;

public class PriceCalculatorTest : UnitLevelServiceInitializer
{
    /// <summary>Plan ids of this class never collide: a plan keeps its first script for the life of the host (IDEAS 1).</summary>
    private const int WebsitePlan = 1;

    private const int BrokenPlan = 9;

    [Fact]
    public async Task CalculatePackage_KeepsTheFirstScriptOfAPlan()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var first = await calculator.CalculatePackage(WebsitePlan, WebsitePlanCalculator.Source, Input(2, 50L * 1073741824));
        // a later, different script for the same plan is ignored until the process restarts
        var second = await calculator.CalculatePackage(WebsitePlan, "this is not valid c#", Input(2, 50L * 1073741824));

        Assert.Equal(180_000, first.Price);
        Assert.Equal((short)100, first.Days);
        Assert.Equal(1, first.PlanId);
        Assert.Equal(first.Price, second.Price);
    }

    [Fact]
    public async Task CalculatePackage_ConcurrentFirstUse_CompilesOnce()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        // every instance of the script reports its own number as the price
        var counting = """
            using System.Threading;
            using PhotonBypass.Domain.Plan;

            public class Calculator : IPlanCalculator
            {
                private static int instances;

                public Calculator()
                {
                    Interlocked.Increment(ref instances);
                }

                public PlanQuote Compute(PlanCalcInput input)
                {
                    return new PlanQuote { Price = instances, Days = 30, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null };
                }
            }
            """;

        var quotes = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => calculator.CalculatePackage(50, counting, Input(1, 25L * 1073741824)))));

        Assert.All(quotes, quote => Assert.Equal(1, quote.Price));
    }

    [Fact]
    public async Task CalculatePackage_BrokenScript_FailsTheSameWayEveryTime()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var first = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(BrokenPlan, "this is not valid c#", Input(1, 25L * 1073741824)));
        var second = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(BrokenPlan, "public class Other { }", Input(1, 25L * 1073741824)));

        // compiled once, failure cached: the second call neither compiles nor loads another script
        Assert.Same(first, second);
    }

    public static TheoryData<int?, int?, int, short, byte, long?> WebsiteFormulaPoints => new()
    {
        // users, traffic in GB, price (Toman, Docs/35), days, connections, traffic out
        { 4, 50, 200_000, 85, 4, 50L * 1073741824 },
        { 6, 50, 220_000, 75, 6, 50L * 1073741824 },
        { 1, 24, 70_000, 60, 1, 24L * 1073741824 },
        { 1, 25, 120_000, 90, 1, 25L * 1073741824 },
        // an open traffic axis stays open: null in, null out — never a zero-byte quota
        { 1, null, 70_000, 60, 1, null },
        { null, 50, 170_000, 120, 1, 50L * 1073741824 },
    };

    [Theory]
    [MemberData(nameof(WebsiteFormulaPoints))]
    public async Task CalculatePackage_WebsiteFormula_AtTheBoundaries(
        int? users, int? gigabytes, int price, short days, byte connections, long? traffic)
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var traffic_bytes = gigabytes is int gigs ? gigs * 1073741824L : (long?)null;
        var input = new PlanCalcInput { PlanId = WebsitePlan, Users = users, TrafficBytes = traffic_bytes };

        var quote = await calculator.CalculatePackage(WebsitePlan, WebsitePlanCalculator.Source, input);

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
        var input = new PlanCalcInput { PlanId = WebsitePlan, Users = 300, TrafficBytes = 25L * 1073741824 };

        // 300 connections cannot be narrowed to the byte axis: the script's
        // checked((byte)users) throws instead of truncating and the host does not wrap it
        await Assert.ThrowsAsync<OverflowException>(() =>
            calculator.CalculatePackage(WebsitePlan, WebsitePlanCalculator.Source, input));
    }

    [Fact]
    public async Task CalculatePackage_InvalidCodeIsACompileError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(BrokenPlan, "this is not valid c#", Input(1, 25L * 1073741824)));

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
            calculator.CalculatePackage(BrokenPlan, broken, Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن باید IPlanCalculator را پیاده کند!", error.UserMessage);
    }

    [Fact]
    public async Task CalculatePackage_MissingCalculatorClassIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        const string broken = "public class Other { }";

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(BrokenPlan, broken, Input(1, 25L * 1073741824)));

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
            calculator.CalculatePackage(BrokenPlan, returns_null, Input(1, 25L * 1073741824)));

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
            calculator.CalculatePackage(BrokenPlan, broken, Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن کامپایل نشد!", error.UserMessage);
        Assert.Contains("CS9035", error.Message);
    }

    [Fact]
    public async Task CalculatePackage_NegativePriceIsAnError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();
        var negative = Script("Price = -1, Days = null, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null");

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(BrokenPlan, negative, Input(1, 25L * 1073741824)));

        Assert.Equal("قیمت محاسبه‌گر نمی‌تواند منفی باشد!", error.UserMessage);
    }

    public static TheoryData<string> OutputsOutsideTheContract => new()
    {
        // a set axis is a real limit: 0 would be an account that expires at
        // once, a zero-byte quota, or "unlimited" in disguise (limitIp 0).
        // Rows keep one time/traffic axis set so they reach their own check
        // instead of the fully-unlimited rejection (Docs/50 D4).
        "Price = 1, Days = 0, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null",
        "Price = 1, Days = -5, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null",
        "Price = 1, Days = null, Connections = 0, TrafficBytes = 53687091200, Bandwidth = null, BandwidthBurst = null",
        "Price = 1, Days = null, Connections = null, TrafficBytes = 0, Bandwidth = null, BandwidthBurst = null",
        // Renewal.RateLimitInMeg is TINYINT
        "Price = 1, Days = null, Connections = null, TrafficBytes = 53687091200, Bandwidth = 256, BandwidthBurst = null",
        // a burst only exists on top of a base and never below or beyond it (Docs/37 D2)
        "Price = 1, Days = null, Connections = null, TrafficBytes = 53687091200, Bandwidth = null, BandwidthBurst = 8",
        "Price = 1, Days = null, Connections = null, TrafficBytes = 53687091200, Bandwidth = 8, BandwidthBurst = 4",
        "Price = 1, Days = null, Connections = null, TrafficBytes = 53687091200, Bandwidth = 4, BandwidthBurst = 256",
    };

    [Theory]
    [MemberData(nameof(OutputsOutsideTheContract))]
    public async Task CalculatePackage_OutputOutsideTheContractIsAnError(string output)
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.CalculatePackage(BrokenPlan, Script(output), Input(1, 25L * 1073741824)));

        Assert.Equal("خروجی محاسبه‌گر پلن نامعتبر است!", error.UserMessage);
    }

    [Fact]
    public async Task CalculatePackage_LimitsAtTheColumnBounds_AreAccepted()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var quote = await calculator.CalculatePackage(WebsitePlan,
            Script("Price = 1, Days = 1, Connections = 1, TrafficBytes = 1, Bandwidth = 255, BandwidthBurst = 255"), Input(1, 25L * 1073741824));

        Assert.Equal((short)1, quote.Days);
        Assert.Equal((byte?)1, quote.Connections);
        Assert.Equal(1, quote.TrafficBytes);
        Assert.Equal(255, quote.Bandwidth);
        Assert.Equal(255, quote.BandwidthBurst);
    }

    [Fact]
    public async Task CalculatePackage_BurstAboveItsBase_IsAccepted()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var quote = await calculator.CalculatePackage(WebsitePlan,
            Script("Price = 1, Days = null, Connections = null, TrafficBytes = 53687091200, Bandwidth = 4, BandwidthBurst = 8"), Input(1, 25L * 1073741824));

        Assert.Equal(4, quote.Bandwidth);
        Assert.Equal(8, quote.BandwidthBurst);
    }

    [Fact]
    public void ValidateScript_AcceptsTheWebsiteScript()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        calculator.ValidateScript(WebsitePlanCalculator.Source);
    }

    [Fact]
    public void ValidateScript_BrokenCodeIsACompileError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var error = Assert.Throws<UserException>(() => calculator.ValidateScript("this is not valid c#"));

        Assert.Equal("کد محاسبه‌گر پلن کامپایل نشد!", error.UserMessage);
        Assert.Contains("CS1002", error.Message);
    }

    [Fact]
    public void ValidateScript_NeverDisturbsThePerPlanCache()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        // the plan's live calculator is compiled first; validating a
        // different script afterwards must neither replace it (the plan
        // keeps its first script until restart) nor report a script change
        var live = calculator.GetCalculator(WebsitePlan, WebsitePlanCalculator.Source);

        calculator.ValidateScript(Script("Price = 7, Days = null, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null"));

        Assert.Same(live, calculator.GetCalculator(WebsitePlan, WebsitePlanCalculator.Source));
    }

    /// <summary>Reads every axis of the input, so the tester result reflects what the script received.</summary>
    private const string EchoScript = """
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                return new PlanQuote
                {
                    Price = (input.GroupCode == "website" ? 500 : 0) + (input.Users ?? 0) * 10,
                    Days = (short?)(input.Days ?? 30),
                    Connections = (byte?)(input.Users ?? 1),
                    TrafficBytes = input.TrafficBytes,
                    Bandwidth = input.Bandwidth,
                    BandwidthBurst = input.Bandwidth is int rate ? rate + 2 : null,
                };
            }
        }
        """;

    [Fact]
    public async Task TestScript_ReturnsTheQuoteAndStampsThePlanIdOfTheInput()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var quote = await calculator.TestScript(EchoScript, new PlanCalcInput
        {
            PlanId = 77,
            GroupCode = "website",
            Users = 3,
            Days = 45,
            TrafficBytes = 25L * 1073741824,
            Bandwidth = 10,
        });

        Assert.Equal(530, quote.Price);
        Assert.Equal((short)45, quote.Days);
        Assert.Equal((byte)3, quote.Connections);
        Assert.Equal(25L * 1073741824, quote.TrafficBytes);
        Assert.Equal(10, quote.Bandwidth);
        // the echo derives the burst from the bandwidth input (Docs/37 D2 shape)
        Assert.Equal(12, quote.BandwidthBurst);
        // the host stamps the plan id, never the script
        Assert.Equal(77, quote.PlanId);
    }

    [Fact]
    public async Task TestScript_FullyUnlimitedOutput_IsAContractError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        // Docs/50 D4: a grant with neither a time nor a traffic limit would
        // never end — nothing queued behind it could start
        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.TestScript(Script("Price = 1, Days = null, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null"),
                new PlanCalcInput { PlanId = 1, GroupCode = "website" }));

        Assert.Equal("پلن باید زمان یا ترافیک محدود داشته باشد!", error.UserMessage);
    }

    [Fact]
    public async Task TestScript_InvalidOutput_IsAContractError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.TestScript(Script("Price = 1, Days = 0, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null"),
                Input(1, 25L * 1073741824)));

        Assert.Equal("خروجی محاسبه‌گر پلن نامعتبر است!", error.UserMessage);
    }

    [Fact]
    public async Task TestScript_BrokenCode_IsACompileError()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var error = await Assert.ThrowsAsync<UserException>(() =>
            calculator.TestScript("this is not valid c#", Input(1, 25L * 1073741824)));

        Assert.Equal("کد محاسبه‌گر پلن کامپایل نشد!", error.UserMessage);
        Assert.Contains("CS1002", error.Message);
    }

    [Fact]
    public async Task TestScript_NeverDisturbsThePerPlanCache()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        // the plan's live calculator is compiled first; testing a different
        // script afterwards must neither replace it (Docs/33 D10) nor report
        // a script change
        var live = calculator.GetCalculator(WebsitePlan, WebsitePlanCalculator.Source);

        var quote = await calculator.TestScript(
            Script("Price = 7, Days = null, Connections = null, TrafficBytes = 53687091200, Bandwidth = null, BandwidthBurst = null"),
            Input(1, 25L * 1073741824));

        Assert.Equal(7, quote.Price);
        Assert.Same(live, calculator.GetCalculator(WebsitePlan, WebsitePlanCalculator.Source));
    }

    [Fact]
    public void WebsiteScript_SeedMirrorMatchesSource()
    {
        using var scope = App.Services.CreateScope();
        var configured = scope.ServiceProvider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]!;
        var sql = File.ReadAllLines(Path.Combine(LocalDatabaseInitializer.ResolveSqlDirectory(configured), "PricingPlan.sql"));

        // the SQL seed is gone (the plan is created manually); the one SQL
        // copy of the script is the guarded hezar-toman refresh (Docs/35 D6)
        var start = Array.FindIndex(sql, line => line.StartsWith("N'using PhotonBypass.Domain.Plan;"));
        Assert.True(start >= 0, "The script literal was not found in PricingPlan.sql");

        var end = Array.FindIndex(sql, start, line => line.Trim() == "'" || line == "',");
        Assert.True(end > start, "The script literal is not closed in PricingPlan.sql");

        var script = sql[start][2..] + Environment.NewLine + string.Join(Environment.NewLine, sql[(start + 1)..end]);

        Assert.Equal(Normalize(WebsitePlanCalculator.Source), Normalize(script));
    }

    /// <summary>A minimal calculator returning the given quote initializer.</summary>
    private static string Script(string output) => $$"""
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                return new PlanQuote { {{output}} };
            }
        }
        """;

    private static string Normalize(string code)
    {
        return string.Join('\n', code.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    private static PlanCalcInput Input(int users, long traffic) => new()
    {
        PlanId = WebsitePlan,
        GroupCode = "website",
        Users = users,
        TrafficBytes = traffic,
    };
}
