namespace PhotonBypass.Application.Plan.Model;

public class PlanStateModel
{
    public string? RemainsTitle { get; init; }

    public int? RemainsTrafficPercent { get; init; }

    public int? RemainsTimePercent { get; init; }

    public int? SimultaneousUserCount { get; init; }

    /// <summary>
    /// Docs/50 D3: the queue summary line — the queued grants' count, their total days and
    /// traffic, and the whole queue's end as an upper bound («حداکثر تا …»). Null when
    /// nothing is queued behind the current grant.
    /// </summary>
    public string? QueueTitle { get; init; }
}
