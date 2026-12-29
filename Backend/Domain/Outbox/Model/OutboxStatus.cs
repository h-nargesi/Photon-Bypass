namespace PhotonBypass.Domain.Outbox.Model;

/// <summary>
/// The state of one outbox work item (Docs/52 §9, Docs/56 D7). The atomic
/// claim flips <see cref="Pending"/> → <see cref="Running"/>; an outcome write
/// moves it on, fenced by the attempt number that owns the claim. An expired
/// lease reclaims a dead <see cref="Running"/> row.
/// </summary>
public enum OutboxStatus : byte
{
    /// <summary>Dispatched, waiting for a claim. <c>NextDueAt</c> is the earliest retry time.</summary>
    Pending = 0,

    /// <summary>Claimed by a worker. <c>NextDueAt</c> holds the claim lease deadline.</summary>
    Running = 1,

    /// <summary>Confirmed applied on the required destinations (<c>AppliedAt</c> stamped).</summary>
    Applied = 2,

    /// <summary>Terminal: the attempts of the current run are exhausted; <c>Reason</c> says why.</summary>
    Failed = 3,

    /// <summary>Terminal: the operation is obsolete (superseded) and was closed without sending.</summary>
    Closed = 4,
}
