using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;
using PhotonBypass.Domain.Static;
using PhotonBypass.Test;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class PricingPlanRepositoryMoq : Mock<IPricingPlanRepository>, IUnitLevelService
{
    public List<PricingPlanEntity> Data { get; } =
    [
        new()
        {
            Id = 1,
            GroupId = 1,
            Name = PricingPlanEntity.WebsiteName,
            Title = "ترافیکی",
            Description = "بسته ترافیک وب‌سایت",
            CalculatorCode = WebsitePlanCalculator.Source,
            Active = true,
            TrafficBase = 25 * StaticValues.BytesInGigLong,
            TrafficCeiling = 300 * StaticValues.BytesInGigLong,
            ConnectionsBase = 1,
            ConnectionsCeiling = 255,
        },
    ];

    public PricingPlanRepositoryMoq()
    {
        Setup(x => x.GetPlan(It.IsAny<int>()))
            .Returns<int>(id => Task.FromResult(Data.FirstOrDefault(plan => plan.Id == id)));

        Setup(x => x.GetForPurchase(It.IsAny<int>(), It.IsAny<int?>()))
            .Returns<int, int?>((group_id, realm_id) =>
            {
                var rows = Data.Where(plan => plan.Active && plan.GroupId == group_id).ToList();
                if (realm_id != null)
                {
                    rows = rows.Where(plan => plan.RealmIds.Count == 0 || plan.RealmIds.Contains(realm_id.Value)).ToList();
                }

                return Task.FromResult(rows);
            });

        Setup(x => x.DbContext).Returns(global::Moq.Mock.Of<IDbContext>());
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<PricingPlanRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<PricingPlanRepositoryMoq>().Object);
    }
}
