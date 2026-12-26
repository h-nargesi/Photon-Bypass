using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Domain.Plan.Model;

/// <summary>
/// One transition of a grant row (Docs/50 D8, phase 7) — written by the transition service
/// and nothing else: the row's place in the timeline, the start observed for it, and — for a
/// first-auth grant that is still waiting — the deadline counted from that start.
/// <see cref="FromState"/> makes the write conditional: a row another stamper already moved
/// (the hourly job and the x-ui collector both stamp) is left alone and not reported.
/// </summary>
public sealed record GrantStamp(
    int RenewalId,
    RenewalState FromState,
    RenewalState State,
    DateTime? StartAt,
    DateTime? PendingDeadline,
    long? UsageAtStart = null);
