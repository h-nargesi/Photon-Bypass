using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface IPricingPlanRepository : IEditableRepository<PricingPlanEntity>
{
    /// <summary>
    /// Active plans a pricing group offers, without the calculator script. A
    /// plan bound to no realm is offered in every realm.
    /// </summary>
    Task<List<PricingPlanChoice>> GetForPurchase(int group_id, int? realm_id);

    /// <summary>One active plan with its script and the code of its group — the quote path.</summary>
    Task<PricingPlanEntity?> GetForQuote(int plan_id);

    /// <summary>Whether any plan still belongs to the group — the admin delete guard (Docs/28).</summary>
    Task<bool> AnyOfGroup(int group_id);

    /// <summary>Every plan with its script: the startup compile (Docs/29).</summary>
    Task<List<PricingPlanEntity>> GetAll();
}
