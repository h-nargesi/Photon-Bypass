using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface IPricingPlanRepository : IEditableRepository<PricingPlanEntity>
{
    Task<PricingPlanEntity?> GetPlan(int id);

    Task<List<PricingPlanEntity>> GetForPurchase(int group_id, int? realm_id);
}
