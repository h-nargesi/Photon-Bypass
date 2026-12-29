using PhotonBypass.Domain.Outbox.Entity;
using PhotonBypass.Domain.Outbox.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Outbox;

/// <summary>
/// Transactional-outbox storage (Docs/52 §9, Docs/56 D6–D8). Every method
/// enlists in the caller's open transaction through the shared
/// <c>LocalDbContext</c>, so <see cref="Enqueue"/> commits atomically with the
/// domain write it accompanies; the outcome writers are fenced by the
/// claim's run and attempt numbers so a superseded claim can never overwrite
/// a newer one, and each writes its <c>OutboxAttempt</c> audit row in the same
/// atomic batch.
/// </summary>
public interface IOutboxRepository
{
    /// <summary>
    /// The atomic upsert on the work key (MERGE under HOLDLOCK): no row → a
    /// Pending item is inserted; an open row (Pending/Running) is returned
    /// unchanged — an idempotent dispatch; a terminal row (Applied/Failed/
    /// Closed) is reset for a new run (Run + 1, attempts back at zero).
    /// </summary>
    Task<OutboxEntity> Enqueue(OutboxEffectKind kind, int source_id, int destination_id);

    /// <summary>
    /// The exclusive claim: the oldest due item (Pending whose retry time
    /// passed, or Running whose lease expired — the reclaim counts as the dead
    /// claim's attempt) flips to Running with Attempts + 1 and the given lease
    /// deadline. Null when nothing is due.
    /// </summary>
    Task<OutboxEntity?> ClaimNextDue(DateTime now, TimeSpan lease);

    /// <summary>
    /// Confirmed success: Running → Applied, <c>AppliedAt</c> stamped, the
    /// attempt row written. Fenced by the claim's run and attempt.
    /// </summary>
    Task MarkApplied(int id, int run, byte attempt, DateTime at);

    /// <summary>
    /// A failed or uncertain attempt with retries left: Running → Pending
    /// with the next retry time, the attempt row written. Fenced by the
    /// claim's run and attempt.
    /// </summary>
    Task MarkRetry(int id, int run, byte attempt, OutboxAttemptOutcome outcome, string? reason,
        DateTime next_due, DateTime at);

    /// <summary>
    /// The run's attempts are exhausted: Running → Failed with the terminal
    /// reason, the attempt row written. Fenced by the claim's run and attempt.
    /// </summary>
    Task MarkFailed(int id, int run, byte attempt, OutboxAttemptOutcome outcome, string? reason, DateTime at);

    /// <summary>
    /// Continue (Docs/52 §9): Failed → Pending starting Run + 1 with attempts
    /// back at zero. True only when the item was terminal-failed.
    /// </summary>
    Task<bool> Reactivate(int id);

    /// <summary>
    /// The operation is obsolete: any open or failed state → Closed with the
    /// reason, without sending anything to the server. An applied item is
    /// never closed.
    /// </summary>
    Task<bool> Close(int id, string reason);

    Task<OutboxEntity?> GetById(int id);

    /// <summary>The per-attempt audit of an item, oldest first — kept across runs.</summary>
    Task<List<OutboxAttemptEntity>> GetAttempts(int outbox_id);
}
