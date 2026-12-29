using PhotonBypass.Domain.Outbox;
using PhotonBypass.Domain.Outbox.Entity;
using PhotonBypass.Domain.Outbox.Model;
using Serilog;

namespace PhotonBypass.Application.Outbox;

/// <summary>
/// The result of one effect attempt (Docs/52 §9, Docs/56 D9): what the
/// handler answers. <see cref="OutboxAttemptOutcome.Uncertain"/> (a lost
/// acknowledgement) retries like a failure — the handler of the next attempt
/// reconciles against the server state before re-sending.
/// </summary>
public sealed record OutboxApplyResult(OutboxAttemptOutcome Outcome, string? Reason = null)
{
    public static OutboxApplyResult Succeeded { get; } = new(OutboxAttemptOutcome.Succeeded);

    public static OutboxApplyResult Failed(string? reason) => new(OutboxAttemptOutcome.Failed, reason);

    public static OutboxApplyResult Uncertain(string? reason) => new(OutboxAttemptOutcome.Uncertain, reason);
}

/// <summary>
/// The server operation behind an outbox work item (Docs/56 D10) — the only
/// place a real effect lives. One implementation per
/// <see cref="OutboxEffectKind"/>, resolved from the DI collection; it reads
/// live domain state at apply time (the outbox row carries no payload) and
/// answers with an <see cref="OutboxApplyResult"/>.
/// </summary>
public interface IOutboxEffectHandler
{
    OutboxEffectKind Kind { get; }

    Task<OutboxApplyResult> ApplyAsync(OutboxEntity item, CancellationToken cancellation);
}

/// <summary>
/// The server-application worker core of the transactional outbox
/// (Docs/52 §9, Docs/56 D9). Producers call <see cref="Enqueue"/> inside
/// their transaction and <see cref="RunDueAsync"/> right after the commit
/// (the first attempt runs as soon as the work is dispatched); the
/// <see cref="OutboxWorker"/> Quartz job keeps polling every few seconds.
/// </summary>
public interface IOutboxService
{
    /// <summary>Docs/52 §9: the attempt limit per run — three, then terminal failure.</summary>
    public const int MaxAttemptsPerRun = 3;

    /// <summary>Docs/52 §9: five seconds after the preceding failure.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a claim owns its item: a worker that dies mid-attempt leaves
    /// a Running row whose expired lease the next claim reclaims (the reclaim
    /// counts as the dead claim's attempt).
    /// </summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Records owed server work inside the caller's open transaction — the
    /// row commits atomically with the domain write it accompanies. Run the
    /// first attempt through <see cref="RunDueAsync"/> after the commit.
    /// </summary>
    Task<OutboxEntity> Enqueue(OutboxEffectKind kind, int source_id, int destination_id);

    /// <summary>
    /// Claims and applies every due item, oldest first, and returns how many
    /// were processed. Safe to run concurrently: the claim is exclusive and
    /// the outcome writes are fenced.
    /// </summary>
    Task<int> RunDueAsync(CancellationToken cancellation = default);

    /// <summary>
    /// Continue (Docs/52 §9): reactivates a terminal-failed item for a new
    /// run of up to three attempts. The caller rechecks the operation's
    /// current eligibility first — this method does not.
    /// </summary>
    Task<bool> Reactivate(int id);

    /// <summary>
    /// The operation is obsolete (superseded): close the item without sending
    /// anything to the server.
    /// </summary>
    Task<bool> Close(int id, string reason);
}

class OutboxService(
    IOutboxRepository outbox_repo,
    IEnumerable<IOutboxEffectHandler> handlers,
    TimeProvider time_provider) : IOutboxService
{
    private IOutboxRepository OutboxRepo { get; } = outbox_repo;

    private IEnumerable<IOutboxEffectHandler> Handlers { get; } = handlers;

    private TimeProvider TimeProvider { get; } = time_provider;

    public Task<OutboxEntity> Enqueue(OutboxEffectKind kind, int source_id, int destination_id)
    {
        return OutboxRepo.Enqueue(kind, source_id, destination_id);
    }

    public async Task<int> RunDueAsync(CancellationToken cancellation = default)
    {
        var processed = 0;

        while (!cancellation.IsCancellationRequested)
        {
            var now = TimeProvider.GetUtcNow().UtcDateTime;

            var claim = await OutboxRepo.ClaimNextDue(now, IOutboxService.ClaimLease);

            if (claim == null)
            {
                break;
            }

            processed++;

            await ApplyAsync(claim, cancellation);
        }

        return processed;
    }

    public Task<bool> Reactivate(int id)
    {
        return OutboxRepo.Reactivate(id);
    }

    public Task<bool> Close(int id, string reason)
    {
        return OutboxRepo.Close(id, reason);
    }

    private async Task ApplyAsync(OutboxEntity claim, CancellationToken cancellation)
    {
        var (result, permanent) = await SafeApplyAsync(claim, cancellation);
        var at = TimeProvider.GetUtcNow().UtcDateTime;

        if (result.Outcome == OutboxAttemptOutcome.Succeeded)
        {
            await OutboxRepo.MarkApplied(claim.Id, claim.Run, claim.Attempts, at);
            return;
        }

        // Docs/52 §9: the attempts of the current run are exhausted — the
        // terminal failure keeps its reason; the grant, debit and payment
        // outcome stay committed. Automatic dispatch respects the failure
        // until Continue reactivates the item. A permanently unanswerable
        // item (no handler for its kind) skips straight to terminal.
        if (permanent || claim.Attempts >= IOutboxService.MaxAttemptsPerRun)
        {
            await OutboxRepo.MarkFailed(claim.Id, claim.Run, claim.Attempts, result.Outcome, result.Reason, at);
            return;
        }

        await OutboxRepo.MarkRetry(claim.Id, claim.Run, claim.Attempts, result.Outcome, result.Reason,
            at + IOutboxService.RetryDelay, at);
    }

    private async Task<(OutboxApplyResult Result, bool Permanent)> SafeApplyAsync(OutboxEntity claim, CancellationToken cancellation)
    {
        var handler = Handlers.FirstOrDefault(handler => handler.Kind == claim.Kind);

        if (handler == null)
        {
            // Docs/56 D10: an unhandled kind is a programming error surfaced
            // as a terminal failure, never a silent skip — retrying cannot
            // make a handler appear in a running process.
            var reason = $"No effect handler is registered for kind {claim.Kind}.";

            Log.Error("[outbox] {Reason} (item {Id}, source {SourceId})", reason, claim.Id, claim.SourceId);

            return (OutboxApplyResult.Failed(reason), true);
        }

        try
        {
            return (await handler.ApplyAsync(claim, cancellation), false);
        }
        catch (Exception error)
        {
            Log.Error(error, "[outbox] Effect handler threw (item {Id}, kind {Kind})", claim.Id, claim.Kind);

            return (OutboxApplyResult.Failed(error.Message), false);
        }
    }
}
