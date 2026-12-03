using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Static;
using Serilog;

namespace PhotonBypass.Infra.Services;

/// <summary>
/// Compiles every pricing plan at startup (Docs/29): a broken script shows up
/// in the boot log instead of at a customer's purchase, and no request pays
/// the compile. A failing database or script is logged and the host still
/// starts.
/// </summary>
public sealed class PlanCalculatorWarmup(IServiceScopeFactory scopeFactory, IPriceCalculator calculator) : IHostedService
{
    private readonly IServiceScopeFactory scope_factory = scopeFactory;
    private readonly IPriceCalculator calculator = calculator;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        List<PricingPlanEntity> plans;

        try
        {
            using var scope = scope_factory.CreateScope();
            plans = await scope.ServiceProvider.GetRequiredService<IPricingPlanRepository>().GetAll();
        }
        catch (Exception error)
        {
            Log.Error(error, "Pricing-plan warm-up could not read the plans; each plan is compiled on its first purchase instead.");
            return;
        }

        foreach (var plan in plans)
        {
            try
            {
                calculator.GetCalculator(plan.Id, plan.CalculatorCode);
            }
            catch (Exception error)
            {
                Log.Error(error, "Pricing plan {PlanId} ({PlanName}): its calculator is unusable; purchases of this plan fail until the script is fixed and the process restarts.",
                    plan.Id, plan.Name);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
