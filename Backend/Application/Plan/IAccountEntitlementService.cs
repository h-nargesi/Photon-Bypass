namespace PhotonBypass.Application.Plan;

using PhotonBypass.Domain.Plan.Timeline;

/// <summary>
/// The sequential timeline of one account (Docs/50): the pure <see cref="PlanTimeline"/>
/// evaluation over the account's grant rows. Phase 4 materialized it as a shadow beside the
/// <c>PlanState</c> view; phase 5 is the read switch — per-request readers (dashboard, gates,
/// staleness, purchase guards) evaluate fresh through <see cref="EvaluateAccount"/>, while
/// the bulk readers (monitoring, capacity, account list) read the materialized
/// <c>AccountEntitlement</c> rows refreshed by <see cref="Run"/> every hour.
/// </summary>
public interface IAccountEntitlementService
{
    /// <summary>
    /// Materializes <c>AccountEntitlement</c> for every account (one row each) from the
    /// timeline engine, beside the <c>PlanState</c> view, and logs every divergence of the
    /// engine's merged-lookahead answer (the tail) against the decision source.
    /// </summary>
    Task Run();

    /// <summary>
    /// The account's timeline, evaluated fresh: the renewal rows mapped through the
    /// legacy-cohort rule (Docs/50 D11) plus the decision source's usage. Hot-path safe —
    /// the queue cap (D9) keeps one account's row count small.
    /// </summary>
    Task<TimelineEvaluation> EvaluateAccount(int account_id);
}
