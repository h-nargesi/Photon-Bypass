using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// The merge policy of IPlanPurchase.Quote (Docs/29): an axis the plan
/// constrains takes the client's value, an axis it leaves open takes the
/// calculator's.
/// </summary>
public class PlanPurchaseTest : UnitLevelServiceInitializer
{
    private const int ConstrainedPlanId = 2;

    private const int FirstAuthPlanId = 3;

    private const int UnlimitedPlanId = 4;

    /// <summary>A calculator that leaves days unlimited — the fa contract break (Docs/39 D11).
    /// Traffic stays set so the fully-unlimited rejection (Docs/50 D4) stays out of the way.</summary>
    private const string UnlimitedDaysScript = """
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                return new PlanQuote
                {
                    Price = 1000,
                    Days = null,
                    TrafficBytes = 53687091200,
                    Connections = 1,
                    Bandwidth = null,
                    BandwidthBurst = null,
                };
            }
        }
        """;

    [Fact]
    public async Task Quote_FirstAuthPlan_StampsThePlanRow()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);
        AddFirstAuthPlan(scope.ServiceProvider, WebsitePlanCalculator.Source);

        // the website calculator's days are open: the quote still carries them
        var quote = await purchase.Quote(actor, target, null, FirstAuthPlanId, null, null, null, null);

        Assert.True(quote.StartsOnFirstAuth);
        Assert.Equal((short?)14, quote.ActivationDeadlineDays);
        Assert.NotNull(quote.Days);
    }

    [Fact]
    public async Task Quote_FirstAuthPlanWithoutADaysAxis_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);
        AddFirstAuthPlan(scope.ServiceProvider, UnlimitedDaysScript);

        // Docs/39 D11: fa without a finite time window is a contract break
        var error = await Assert.ThrowsAsync<UserException>(() =>
            purchase.Quote(actor, target, null, FirstAuthPlanId, null, null, null, null));

        Assert.Equal("پلن «شروع با اولین اتصال» باید مدت زمان محدود داشته باشد!", error.UserMessage);
    }

    [Fact]
    public async Task Quote_NormalPlan_LeavesTheFirstAuthFieldsUnset()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);

        var quote = await purchase.Quote(actor, target, null, 1, 2, 30, 50, null);

        Assert.False(quote.StartsOnFirstAuth);
        Assert.Null(quote.ActivationDeadlineDays);
    }

    [Fact]
    public async Task Quote_ConstrainedAxis_TakesTheClientsValue()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);
        AddConstrainedPlan(scope.ServiceProvider);

        // the calculator alone would say 60 days / no bandwidth for an empty traffic
        var quote = await purchase.Quote(actor, target, null, ConstrainedPlanId, null, 90, null, 40);

        Assert.Equal(ConstrainedPlanId, quote.PlanId);
        Assert.Equal((short?)90, quote.Days);
        Assert.Equal(40, quote.Bandwidth);
        Assert.Equal((byte?)1, quote.Connections);
        Assert.Equal(70_000, quote.Price);
    }

    [Fact]
    public async Task Quote_OpenAxis_TakesTheCalculatorsValue()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);

        // the website plan leaves days open: the sent 30 is dropped
        var quote = await purchase.Quote(actor, target, null, 1, 2, 30, 50, null);

        Assert.Equal((short?)100, quote.Days);
        Assert.Equal((byte?)2, quote.Connections);
        Assert.Equal(50L * StaticValues.BytesInGigLong, quote.TrafficBytes);
        Assert.Null(quote.Bandwidth);
        Assert.Equal(180_000, quote.Price);
    }

    public static TheoryData<short?, int?, string> AxisRejections => new()
    {
        { null, 40, "مقدار روز را انتخاب کنید!" },
        { 15, 40, "مقدار روز خارج از محدودهٔ پلن است!" },
        { 400, 40, "مقدار روز خارج از محدودهٔ پلن است!" },
        { 45, 40, "مقدار روز باید مضرب پایهٔ پلن باشد!" },
        { 90, null, "مقدار پهنای‌باند را انتخاب کنید!" },
        { 90, 25, "مقدار پهنای‌باند باید مضرب پایهٔ پلن باشد!" },
    };

    [Theory]
    [MemberData(nameof(AxisRejections))]
    public async Task Quote_OutOfStepAxisValue_IsRejected(short? days, int? bandwidth, string message)
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);
        AddConstrainedPlan(scope.ServiceProvider);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            purchase.Quote(actor, target, null, ConstrainedPlanId, null, days, null, bandwidth));

        Assert.Equal(message, error.UserMessage);
    }

    [Fact]
    public async Task Quote_FullyUnlimitedPlan_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);
        AddPlainPlan(scope.ServiceProvider, UnlimitedPlanId, FullyUnlimitedScript);

        // Docs/50 D4: a grant with neither a time nor a traffic limit would
        // never end — nothing queued behind it could start
        var error = await Assert.ThrowsAsync<UserException>(() =>
            purchase.Quote(actor, target, null, UnlimitedPlanId, null, null, null, null));

        Assert.Equal("پلن باید زمان یا ترافیک محدود داشته باشد!", error.UserMessage);
    }

    [Fact]
    public async Task Quote_GroupWithoutAnyActivePlan_IsRefusedWithAClearMessage()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);

        // a pricing group with no active plan is a configuration problem, not
        // a missing plan id: it gets its own message (Docs/29)
        scope.ServiceProvider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Clear();

        var error = await Assert.ThrowsAsync<UserException>(() =>
            purchase.Quote(actor, target, null, null, null, null, null, null));

        Assert.Equal("هیچ پلن فعالی برای گروه شما تعریف نشده است!", error.UserMessage);
    }

    private static (PanelUserEntity Actor, PanelUserEntity Target) Users(IServiceProvider provider)
    {
        var users = provider.GetRequiredService<PanelUserRepositoryMoq>().Data;
        return (users["User99"], users["User10"]);
    }

    private static void AddConstrainedPlan(IServiceProvider provider)
    {
        provider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Add(new PricingPlanEntity
        {
            Id = ConstrainedPlanId,
            GroupId = 1,
            Name = "constrained",
            Title = "روز و پهنای‌باند",
            Description = "",
            CalculatorCode = WebsitePlanCalculator.Source,
            DaysBase = 30,
            DaysCeiling = 360,
            BandwidthBase = 10,
            BandwidthCeiling = 100,
        });
    }

    private static void AddFirstAuthPlan(IServiceProvider provider, string calculator_code)
    {
        provider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Add(new PricingPlanEntity
        {
            Id = FirstAuthPlanId,
            GroupId = 1,
            Name = "first-auth",
            Title = "شروع با اولین اتصال",
            Description = "",
            CalculatorCode = calculator_code,
            // Docs/39 D2: the plan carries the flag and its activation deadline
            StartsOnFirstAuth = true,
            ActivationDeadlineDays = 14,
        });
    }

    /// <summary>A calculator quoting neither a time nor a traffic limit (Docs/50 D4).</summary>
    private const string FullyUnlimitedScript = """
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                return new PlanQuote
                {
                    Price = 1000,
                    Days = null,
                    TrafficBytes = null,
                    Connections = 1,
                    Bandwidth = null,
                    BandwidthBurst = null,
                };
            }
        }
        """;

    private static void AddPlainPlan(IServiceProvider provider, int id, string calculator_code)
    {
        provider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Add(new PricingPlanEntity
        {
            Id = id,
            GroupId = 1,
            Name = "plain-" + id,
            Title = "پلن",
            Description = "",
            CalculatorCode = calculator_code,
        });
    }
}
