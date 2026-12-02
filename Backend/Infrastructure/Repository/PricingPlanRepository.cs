using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class PricingPlanRepository(LocalDbContext context) : EditableRepository<PricingPlanEntity>(context), IPricingPlanRepository
{
    public async Task<PricingPlanEntity?> GetPlan(int id)
    {
        var rows = await FindAsync(statement =>
            statement.Where($"{nameof(PricingPlanEntity.Id)} = {id}"));
        var plan = rows?.FirstOrDefault();
        if (plan == null) return null;

        plan.RealmIds = await RealmIds(plan.Id);
        return plan;
    }

    public async Task<List<PricingPlanEntity>> GetForPurchase(int group_id, int? realm_id)
    {
        var rows = await FindAsync(statement =>
            statement.Where($"{nameof(PricingPlanEntity.GroupId)} = {group_id} AND {nameof(PricingPlanEntity.Active)} = 1")
                .OrderBy($"{nameof(PricingPlanEntity.Name)}"));

        var plans = rows?.ToList() ?? [];

        foreach (var plan in plans)
        {
            plan.RealmIds = await RealmIds(plan.Id);
        }

        if (realm_id == null) return plans;

        return plans
            .Where(plan => plan.RealmIds.Count == 0 || plan.RealmIds.Contains(realm_id.Value))
            .ToList();
    }

    private async Task<List<int>> RealmIds(int plan_id)
    {
        var rows = await QueryAsync<int>(
            "SELECT RealmId FROM PricingPlanRealm WHERE PlanId = @plan_id",
            new { plan_id });

        return rows.ToList();
    }
}
