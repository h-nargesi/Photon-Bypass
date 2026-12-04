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

    /// <summary>One plan of the admin catalog (Docs/32), active or not, with its script.</summary>
    Task<PricingPlanEntity?> GetById(int plan_id);

    /// <summary>
    /// Realm ids per plan in one round trip (the admin list, Docs/32). A plan
    /// missing from the answer has no realm row and is offered everywhere.
    /// </summary>
    Task<Dictionary<int, List<int>>> GetRealms(IReadOnlyCollection<int> plan_ids);

    /// <summary>
    /// Replaces the whole realm set of a plan (Docs/32). Runs inside the
    /// caller's open transaction; an empty set means «every realm».
    /// </summary>
    Task ReplaceRealms(int plan_id, IReadOnlyCollection<int> realm_ids);

    /// <summary>
    /// Whether any invoice quotes this plan — the admin delete guard (Docs/32).
    /// <c>Invoice.PlanId</c> has no FK, so the guard must be explicit.
    /// </summary>
    Task<bool> AnyInvoice(int plan_id);
}
