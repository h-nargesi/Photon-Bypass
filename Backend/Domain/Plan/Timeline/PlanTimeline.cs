namespace PhotonBypass.Domain.Plan.Timeline;

/// <summary>
/// The timeline engine (Docs/50 §3): a pure domain function that decides which grant is
/// active, its start and end, the remaining traffic, "not started" and "plan exhausted".
/// Every reader — dashboard, warnings, purchase guards, estimate, server push — goes through
/// it. It needs no database and no VM, so every scenario is a table test.
/// </summary>
/// <remarks>
/// The sequential policy (D1/D2): each grant starts when the previous grant ends; a grant
/// ends on its first exhausted axis and the other axis's remainder is forfeited; an unlimited
/// (NULL) axis never ends a grant. An observed start overrides the prediction (D8): a
/// traffic boundary is seen at the next evaluation, so a grant ended by traffic chains the
/// next start at <paramref name="now"/> — the D7 approximation.
/// </remarks>
public static class PlanTimeline
{
    public static TimelineEvaluation Evaluate(IReadOnlyList<PlanGrantFacts> grants, DateTime now)
    {
        var segments = new List<GrantView>(grants.Count);
        GrantView? current = null;
        var queued = new List<GrantView>();

        // the previous grant's effective end: the next grant's predicted start
        DateTime? pointer = null;

        foreach (var grant in grants)
        {
            // first-auth lifecycle (Docs/50 D8): a waiting grant at the head, an expired
            // deadline opens the head for the next grant, a queued one stays queued
            if (grant.FirstAuth && grant.ActivationDate is null)
            {
                if (current is null)
                {
                    if (grant.DeadlineAt is { } deadline && deadline <= now)
                    {
                        segments.Add(View(grant, GrantState.Expired, pointer, deadline, QuotaOf(grant), 0));
                        pointer = deadline;
                        continue;
                    }

                    current = View(grant, GrantState.PendingActivation, pointer, grant.DeadlineAt, QuotaOf(grant), 0);
                    segments.Add(current);
                    continue;
                }

                var waiting = View(grant, GrantState.Queued, pointer, null, grant.TrafficBytes, 0);
                segments.Add(waiting);
                queued.Add(waiting);
                continue;
            }

            // a grant never starts before its purchase (D1): a queued grant
            // chains at the previous end (later than its Created), a grant
            // bought onto an already-empty queue starts fresh at its purchase.
            // An activated first-auth grant starts at its activation (Docs/39): its stamped
            // ObservedStart is the moment it reached the head, which only dates the deadline.
            var start = grant.FirstAuth && grant.ActivationDate is { } activated
                ? activated
                : grant.ObservedStart ?? MaxOf(pointer, grant.Created);
            var end = grant.LegacyStacked ? grant.LegacyEndAt
                : grant.Days is { } days ? start.AddDays(days)
                : null;

            var quota = QuotaOf(grant);
            var traffic_exhausted = quota is { } limit && grant.Used >= limit;
            var time_exhausted = end.HasValue && end.Value <= now;

            if (current is null && (traffic_exhausted || time_exhausted))
            {
                // D2: the first exhausted axis ends the grant, the other axis's remainder is
                // forfeited — nothing carries over to the next grant
                var effective_end = time_exhausted ? end!.Value : now;
                segments.Add(View(grant, GrantState.Ended, start, effective_end, quota, grant.Used));
                pointer = effective_end;
                continue;
            }

            if (current is null)
            {
                current = View(grant, GrantState.Active, start, end, quota, grant.Used);
                segments.Add(current);
                // the queue behind an active head chains from its end (the prediction)
                pointer = end;
                continue;
            }

            var queued_view = View(grant, GrantState.Queued, pointer, end, grant.TrafficBytes, 0);
            segments.Add(queued_view);
            queued.Add(queued_view);
            pointer = end;
        }

        var queued_days = queued.Any(view => view.Days is null)
            ? (int?)null
            : queued.Sum(view => (int)view.Days!.Value);

        var queued_traffic = queued.Any(view => view.TrafficBytes is null)
            ? (long?)null
            : queued.Sum(view => view.TrafficBytes!.Value);

        return new TimelineEvaluation
        {
            Segments = segments,
            Current = current,
            QueuedCount = queued.Count,
            QueuedDays = queued_days,
            QueuedTrafficBytes = queued_traffic,
            TailEndAt = TailEnd(current, queued_days),
            TailTrafficLeft = TailTraffic(current, queued_traffic),
        };
    }

    /// <summary>
    /// The effective quota: a legacy stacked head carries its merged allowance; every other
    /// grant its own purchase limit.
    /// </summary>
    private static long? QuotaOf(PlanGrantFacts grant) => grant.LegacyStacked ? grant.LegacyQuota : grant.TrafficBytes;

    /// <summary>A grant never starts before its purchase: the chain end or the purchase, whichever is later.</summary>
    private static DateTime MaxOf(DateTime? chained, DateTime created)
    {
        return chained.HasValue && chained.Value > created ? chained.Value : created;
    }

    /// <summary>
    /// The end of the whole queue as an upper bound (D3): the current grant's end — or, while
    /// its activation is pending, the worst case of activating exactly at the deadline — plus
    /// every queued grant's days.
    /// </summary>
    private static DateTime? TailEnd(GrantView? current, int? queued_days)
    {
        if (current is null || queued_days is null)
        {
            return null;
        }

        var base_end = current.State == GrantState.PendingActivation
            ? current.EndAt is { } deadline && current.Days is { } days ? deadline.AddDays(days) : null
            : current.EndAt;

        return base_end?.AddDays(queued_days.Value);
    }

    private static long? TailTraffic(GrantView? current, long? queued_traffic)
    {
        if (current is null || queued_traffic is null)
        {
            return null;
        }

        // an unlimited axis anywhere makes the tail unbounded
        if (current.TrafficLeft is null)
        {
            return null;
        }

        return current.TrafficLeft.Value + queued_traffic.Value;
    }

    private static GrantView View(PlanGrantFacts grant, GrantState state, DateTime? start, DateTime? end,
        long? quota, long used) => new()
    {
        Id = grant.Id,
        State = state,
        StartAt = start,
        EndAt = end,
        TrafficBytes = quota,
        Used = used,
        TrafficLeft = quota is { } limit ? Math.Max(0, limit - used) : null,
        Connections = grant.Connections,
        Bandwidth = grant.Bandwidth,
        Days = grant.Days,
    };
}
