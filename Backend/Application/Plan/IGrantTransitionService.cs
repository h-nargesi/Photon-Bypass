using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Plan.Timeline;
using Serilog;

namespace PhotonBypass.Application.Plan;

/// <summary>
/// Docs/50 D8/D13 (phase 7): persists what the timeline engine already knows. Every evaluation
/// derives the current grant; this service is the one writer that stamps the rows once a
/// transition has happened — a queued grant that reached the head (<c>Queued → Active</c>
/// with the start observed for it), a grant the timeline shows ended or expired
/// (<c>Consumed</c>/<c>Expired</c>) — and counts a queued first-auth grant's activation
/// deadline from the moment it actually reached the head. A start that is stamped becomes
/// the fact the engine takes over its prediction, so a grant promoted by a traffic boundary
/// keeps its window instead of sliding with every evaluation. When an ordinary grant starts,
/// its owner gets the next-grant notice (D13). Legacy NULL-state rows are never touched: a
/// migrated grant keeps its marker.
/// </summary>
public interface IGrantTransitionService
{
    Task Run();

    /// <summary>
    /// The same pass for a subset of accounts — the x-ui collector runs it for its realm's
    /// accounts after every poll (Docs/50 D7 as amended). Null = every live account.
    /// </summary>
    Task Run(IReadOnlyCollection<int>? only_accounts);
}
