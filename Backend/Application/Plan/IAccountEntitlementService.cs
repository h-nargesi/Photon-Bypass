namespace PhotonBypass.Application.Plan;

/// <summary>
/// Docs/50 phase 4 (shadow): materializes <c>AccountEntitlement</c> — one row per account —
/// from the timeline engine, beside the <c>PlanState</c> view, and logs every divergence
/// against the decision source. No decision path reads the rows yet; the read paths switch
/// in phase 5 once the divergence is zero or explained.
/// </summary>
public interface IAccountEntitlementService
{
    Task Run();
}
