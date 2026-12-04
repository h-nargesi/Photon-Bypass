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

    [Fact]
    public async Task Quote_ConstrainedAxis_TakesTheClientsValue()
    {
        using var scope = App.Services.CreateScope();
        var purchase = scope.ServiceProvider.GetRequiredService<IPlanPurchase>();
        var (actor, target) = Users(scope.ServiceProvider);
        AddConstrainedPlan(scope.ServiceProvider);

        // the calculator alone would say 60 days / no bandwidth for an empty traffic
        var quote = await purchase.Quote(actor, target, null, ConstrainedPlanId, null, 90, null, 40, null);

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
        var quote = await purchase.Quote(actor, target, null, 1, 2, 30, 50, null, null);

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
            purchase.Quote(actor, target, null, ConstrainedPlanId, null, days, null, bandwidth, null));

        Assert.Equal(message, error.UserMessage);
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
            purchase.Quote(actor, target, null, null, null, null, null, null, null));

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
}
