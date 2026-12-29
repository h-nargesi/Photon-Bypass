namespace PhotonBypass.Domain.Outbox.Model;

/// <summary>
/// The outcome of one outbox attempt (Docs/52 §9, Docs/56 D9) — both what the
/// effect handler answers and what the <c>OutboxAttempt</c> audit row stores.
/// <see cref="Uncertain"/> retries like a failure: the handler of the next
/// attempt reconciles against the server state before re-sending.
/// </summary>
public enum OutboxAttemptOutcome : byte
{
    Succeeded = 0,
    Failed = 1,

    /// <summary>The acknowledgement was lost — the operation may or may not have landed.</summary>
    Uncertain = 2,
}
