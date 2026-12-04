using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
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
            // PricingPlan.sql seed: the formula keeps a positive day count up to 8 users
            ConnectionsCeiling = 8,
        },
    ];

    /// <summary>Realm ids per plan; a plan with no entry is offered in every realm.</summary>
    public Dictionary<int, List<int>> Realms { get; } = [];

    /// <summary>Plan ids quoted by an invoice — drives the delete guard of the admin catalog (Docs/33).</summary>
    public HashSet<int> Invoiced { get; } = [];

    public PricingPlanRepositoryMoq(UserGroupRepositoryMoq groups)
    {
        Setup(x => x.GetForPurchase(It.IsAny<int>(), It.IsAny<int?>()))
            .Returns<int, int?>((group_id, realm_id) =>
            {
                var rows = Data
                    .Where(plan => plan.Active && plan.GroupId == group_id)
                    .Where(plan => realm_id == null
                                   || !Realms.TryGetValue(plan.Id, out var realms)
                                   || realms.Count == 0
                                   || realms.Contains(realm_id.Value))
                    .Select(plan => new PricingPlanChoice
                    {
                        Id = plan.Id,
                        GroupId = plan.GroupId,
                        Name = plan.Name,
                        Title = plan.Title,
                        Description = plan.Description,
                        DaysBase = plan.DaysBase,
                        DaysCeiling = plan.DaysCeiling,
                        TrafficBase = plan.TrafficBase,
                        TrafficCeiling = plan.TrafficCeiling,
                        ConnectionsBase = plan.ConnectionsBase,
                        ConnectionsCeiling = plan.ConnectionsCeiling,
                        BandwidthBase = plan.BandwidthBase,
                        BandwidthCeiling = plan.BandwidthCeiling,
                    })
                    .ToList();

                return Task.FromResult(rows);
            });

        Setup(x => x.GetForQuote(It.IsAny<int>()))
            .Returns<int>(id =>
            {
                var plan = Data.FirstOrDefault(plan => plan.Id == id && plan.Active);
                if (plan != null) plan.GroupCode = groups.Data.FirstOrDefault(group => group.Id == plan.GroupId)?.Code ?? "";

                return Task.FromResult(plan);
            });

        Setup(x => x.GetAll())
            .Returns(() => Task.FromResult(Data.OrderBy(plan => plan.Name).ToList()));

        Setup(x => x.GetById(It.IsAny<int>()))
            .Returns<int>(id => Task.FromResult(Data.FirstOrDefault(plan => plan.Id == id)));

        Setup(x => x.GetRealms(It.IsAny<IReadOnlyCollection<int>>()))
            .Returns<IReadOnlyCollection<int>>(ids => Task.FromResult(ids
                .Where(id => Realms.ContainsKey(id))
                .ToDictionary(id => id, id => new List<int>(Realms[id]))));

        Setup(x => x.ReplaceRealms(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()))
            .Returns<int, IReadOnlyCollection<int>>((plan_id, realm_ids) =>
            {
                Realms.Remove(plan_id);

                var ids = realm_ids.Distinct().ToList();

                if (ids.Count > 0)
                {
                    Realms[plan_id] = ids;
                }

                return Task.CompletedTask;
            });

        Setup(x => x.AnyInvoice(It.IsAny<int>()))
            .Returns<int>(plan_id => Task.FromResult(Invoiced.Contains(plan_id)));

        Setup(x => x.Save(It.IsAny<PricingPlanEntity>()))
            .Callback<PricingPlanEntity>(plan =>
            {
                if (plan.Id == 0)
                {
                    plan.Id = Data.Count == 0 ? 1 : Data.Max(row => row.Id) + 1;
                    Data.Add(plan);
                }
            });

        Setup(x => x.Delete(It.IsAny<PricingPlanEntity>()))
            .Callback<PricingPlanEntity>(plan =>
            {
                Data.RemoveAll(row => row.Id == plan.Id);
                Realms.Remove(plan.Id);
            });

        Setup(x => x.AnyOfGroup(It.IsAny<int>()))
            .Returns<int>(group_id => Task.FromResult(Data.Any(plan => plan.GroupId == group_id)));

        Setup(x => x.DbContext).Returns(global::Moq.Mock.Of<IDbContext>());
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<PricingPlanRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<PricingPlanRepositoryMoq>().Object);
    }
}
