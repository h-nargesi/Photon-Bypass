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

    /// <summary>The own time limit of the purchase (the queue summary's unit).</summary>
    public required short? Days { get; init; }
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
