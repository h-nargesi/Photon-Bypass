using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Infra.Services;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.BasicFunctions.Infrastructure;

public class PlanCalculatorWarmupTest : UnitLevelServiceInitializer
{
    private const string BrokenScript = "this is not valid c#";

    [Fact]
    public async Task StartAsync_CompilesEveryPlan_AndKeepsTheHostForABrokenOne()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var plans = provider.GetRequiredService<PricingPlanRepositoryMoq>();

        plans.Data.Add(new PricingPlanEntity
        {
            Id = 2,
            GroupId = 1,
            Name = "broken",
            Title = "خراب",
            Description = "",
            CalculatorCode = BrokenScript,
        });
        // an inactive plan is compiled too: its script is validated before it goes on sale
        plans.Data.Add(new PricingPlanEntity
        {
            Id = 3,
            GroupId = 1,
            Name = "later",
            Title = "بعداً",
            Description = "",
            CalculatorCode = FixedPriceScript(500),
            Active = false,
        });

        var warmup = ActivatorUtilities.CreateInstance<PlanCalculatorWarmup>(provider);
        // a broken plan is logged, never a reason not to start
        await warmup.StartAsync(CancellationToken.None);

        var calculator = provider.GetRequiredService<IPriceCalculator>();
        var input = new PlanCalcInput { PlanId = 1, GroupCode = "website", Users = 2, TrafficBytes = 50 * StaticValues.BytesInGigLong };

        Assert.Equal(180_000, (await calculator.CalculatePackage(1, WebsitePlanCalculator.Source, input)).Price);
        Assert.Equal(500, (await calculator.CalculatePackage(3, FixedPriceScript(500), input)).Price);

        var error = await Assert.ThrowsAsync<UserException>(() => calculator.CalculatePackage(2, BrokenScript, input));

        Assert.Equal("کد محاسبه‌گر پلن کامپایل نشد!", error.UserMessage);
    }

    [Fact]
    public async Task StartAsync_WhenThePlansCannotBeRead_DoesNotThrow()
    {
        using var scope = App.Services.CreateScope();
        var calculator = scope.ServiceProvider.GetRequiredService<IPriceCalculator>();

        var plans = new Mock<IPricingPlanRepository>();
        plans.Setup(repo => repo.GetAll()).ThrowsAsync(new Exception("database down"));

        var services = new ServiceCollection();
        services.AddScoped(_ => plans.Object);
        using var provider = services.BuildServiceProvider();

        var warmup = new PlanCalculatorWarmup(provider.GetRequiredService<IServiceScopeFactory>(), calculator);

        await warmup.StartAsync(CancellationToken.None);

        plans.Verify(repo => repo.GetAll(), Times.Once);
    }

    private static string FixedPriceScript(int price) => $$"""
        using PhotonBypass.Domain.Plan;

        public class Calculator : IPlanCalculator
        {
            public PlanQuote Compute(PlanCalcInput input)
            {
                return new PlanQuote { Price = {{price}}, Days = 30, Connections = null, TrafficBytes = null, Bandwidth = null, BandwidthBurst = null };
            }
        }
        """;
}
