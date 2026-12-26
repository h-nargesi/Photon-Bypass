namespace PhotonBypass.Domain.Plan.Timeline;

/// <summary>One grant as the timeline evaluated it (a segment of the account's timeline).</summary>
public sealed record GrantView
{
    public required int Id { get; init; }

    public required GrantState State { get; init; }

    /// <summary>The effective start: the observed start, else the previous grant's end, else Created.</summary>
    public required DateTime? StartAt { get; init; }

    /// <summary>
    /// The effective time end: explicit (a legacy stacked head), else start + days; null = the
    /// time axis never ends. For a <see cref="GrantState.PendingActivation"/> head this is the
    /// activation deadline (Docs/39 D1); for an ended-by-traffic grant it is the moment the
    /// crossing was seen (Docs/50 D7 — the approximation of the next poll).
    /// </summary>
    public required DateTime? EndAt { get; init; }

    /// <summary>The effective traffic quota; null = the traffic axis never ends.</summary>
    public required long? TrafficBytes { get; init; }

    /// <summary>The usage attributed to this grant by its data plane.</summary>
    public required long Used { get; init; }

    /// <summary>
    /// The remaining traffic of this grant, clamped at zero — the ended grant's remainder is
    /// forfeited, never carried (Docs/50 D2). Null = unlimited.
    /// </summary>
    public required long? TrafficLeft { get; init; }

    /// <summary>The own connection count of the purchase (Docs/50 D6 — applied when this grant runs).</summary>
    public required byte? Connections { get; init; }

    /// <summary>The own bandwidth rate of the purchase (Mbps).</summary>
    public required int? Bandwidth { get; init; }

    /// <summary>The own time limit of the purchase (the queue summary's unit).</summary>
    public required short? Days { get; init; }

    /// <summary>
    /// D3: the time percent against the grant's OWN window (end − start), clamped to 0..100.
    /// Null = no countdown: a pending activation, an unlimited time axis, an inverted window.
    /// </summary>
    public double? TimeLeftPercent(DateTime now)
    {
        if (State != GrantState.Active || EndAt is not { } end || StartAt is not { } start || end <= now)
        {
            return null;
        }

        var window = (end - start).TotalDays;

        return window > 0 ? Math.Clamp(100 * (end - now).TotalDays / window, 0, 100) : null;
    }

    /// <summary>D3: the traffic percent against the grant's OWN quota, clamped to 0..100; null = unlimited axis.</summary>
    public double? TrafficLeftPercent()
    {
        return TrafficBytes is { } quota && quota > 0 && TrafficLeft is { } left
            ? Math.Clamp(100.0 * left / quota, 0, 100)
            : null;
    }

    /// <summary>
    /// The finish-service warning test (Docs/31 D2 semantics on the current grant): either
    /// axis of the CURRENT grant below ten percent. An unlimited axis never fires.
    /// </summary>
    public bool IsFinishing(DateTime now)
    {
        const float finishing_percent = 10f;

        return TimeLeftPercent(now) < finishing_percent ||
               TrafficLeftPercent() < finishing_percent;
    }
}

/// <summary>
/// The evaluated timeline of one account (Docs/50 §3): every grant as a segment, the current
/// grant, the queue summary and the tail — the only authority for "which grant is active, its
/// start and end, the remaining traffic, 'not started' and 'plan exhausted'".
/// </summary>
public sealed record TimelineEvaluation
{
    /// <summary>Every grant in queue order with its evaluated state (the timeline segments).</summary>
    public required IReadOnlyList<GrantView> Segments { get; init; }

    /// <summary>
    /// The head grant: <see cref="GrantState.Active"/> or <see cref="GrantState.PendingActivation"/>.
    /// Null = every grant is ended/expired — nothing usable is left (the D10 realm re-pick gate).
    /// </summary>
    public required GrantView? Current { get; init; }

    /// <summary>The number of grants queued behind the current one.</summary>
    public required int QueuedCount { get; init; }

    /// <summary>The queued grants' total days; null = a queued grant's time axis is unlimited.</summary>
    public required int? QueuedDays { get; init; }

    /// <summary>The queued grants' total traffic; null = a queued grant's traffic axis is unlimited.</summary>
    public required long? QueuedTrafficBytes { get; init; }

    /// <summary>
    /// The end of the whole queue as an upper bound (D3): a grant that ends early by traffic
    /// starts the next one early. Null = unbounded (an unlimited time axis anywhere).
    /// </summary>
    public required DateTime? TailEndAt { get; init; }

    /// <summary>
    /// The traffic left in the whole queue: the current grant's remainder plus the queued
    /// grants' quotas. Null = unbounded.
    /// </summary>
    public required long? TailTrafficLeft { get; init; }

    /// <summary>Any grant the account can still consume (D10: false = the realm re-pick gate opens).</summary>
    public bool HasUsableGrant => Current != null;

    /// <summary>The current grant waits for its first authentication (D8: «شروع نشده»).</summary>
    public bool ActivationPending => Current?.State == GrantState.PendingActivation;
}
