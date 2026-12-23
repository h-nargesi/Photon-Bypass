namespace PhotonBypass.Domain.Plan.Timeline;

/// <summary>
/// The state of one grant inside the evaluated timeline (Docs/50 §2/D8).
/// </summary>
public enum GrantState
{
    /// <summary>Behind an unconsumed grant: starts when the previous grant ends (Docs/50 D1).</summary>
    Queued,

    /// <summary>At the head, waiting for its first authentication; the deadline is running (Docs/50 D8).</summary>
    PendingActivation,

    /// <summary>The head grant with no exhausted axis yet.</summary>
    Active,

    /// <summary>Ended by its first exhausted axis; the other axis's remainder is forfeited (Docs/50 D2).</summary>
    Ended,

    /// <summary>A first-auth grant whose activation deadline passed unused (Docs/50 D8).</summary>
    Expired,
}

/// <summary>
/// One purchase of an account as the timeline engine sees it (Docs/50 D1): a grant with its
/// own limits, its observed usage and the facts the legacy cohort rows carry. The caller maps
/// <c>Renewal</c> rows into this shape; the engine never touches storage or a data plane.
/// </summary>
public sealed record PlanGrantFacts
{
    public required int Id { get; init; }

    /// <summary>The purchase time — the start of the first grant of an empty queue.</summary>
    public required DateTime Created { get; init; }

    /// <summary>Own time limit; null = unlimited axis (D2: never ends a grant).</summary>
    public required short? Days { get; init; }

    /// <summary>Own traffic quota; null = unlimited axis.</summary>
    public required long? TrafficBytes { get; init; }

    /// <summary>Own connection count (Docs/50 D6 — per grant, applied when it runs).</summary>
    public byte? Connections { get; init; }

    /// <summary>Own bandwidth rate (Mbps); the burst rides the source row, not the timeline.</summary>
    public int? Bandwidth { get; init; }

    /// <summary>
    /// First-auth lifecycle (Docs/39): the grant waits for its first session; while
    /// <see cref="ActivationDate"/> is null the deadline <see cref="DeadlineAt"/> runs.
    /// </summary>
    public bool FirstAuth { get; init; }

    /// <summary>Observed first-auth activation (Docs/39 D13); null while pending.</summary>
    public DateTime? ActivationDate { get; init; }

    /// <summary>
    /// The activation deadline while pending — the row's <c>ExpirationDate</c> (Docs/39 D1).
    /// A pending grant whose deadline passed becomes <see cref="GrantState.Expired"/> and the
    /// next grant starts (Docs/50 D8).
    /// </summary>
    public DateTime? DeadlineAt { get; init; }

    /// <summary>Usage attributed to this grant by its data plane; queued grants carry 0.</summary>
    public long Used { get; init; }

    /// <summary>
    /// An observed actual start (the router's end-time of the exact assignment row, else the
    /// earliest session after the grant reached the head — Docs/50 D8): overrides the
    /// prediction.
    /// </summary>
    public DateTime? ObservedStart { get; init; }

    /// <summary>
    /// Legacy cohort head (Docs/50 D11, pre-migration rows with a NULL state): the stacked
    /// merged columns are the grant's own limits. The engine reads the explicit quota and end
    /// instead of deriving them; <see cref="Days"/>/<see cref="TrafficBytes"/> stay the row's
    /// own limits for the queue summary.
    /// </summary>
    public bool LegacyStacked { get; init; }

    /// <summary>The stacked end of a legacy head (= its stored <c>ExpirationDate</c>).</summary>
    public DateTime? LegacyEndAt { get; init; }

    /// <summary>The stacked allowance of a legacy head (= its stored <c>CumulativeTrafficLeft</c>).</summary>
    public long? LegacyQuota { get; init; }
}
