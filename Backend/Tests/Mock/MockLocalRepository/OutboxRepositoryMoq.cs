using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Outbox;
using PhotonBypass.Domain.Outbox.Entity;
using PhotonBypass.Domain.Outbox.Model;
using PhotonBypass.Tools;
using PhotonBypass.Test;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

/// <summary>
/// In-memory mirror of <c>OutboxRepository</c> (Docs/56 D6–D8): the same
/// upsert-by-key, exclusive claim, fenced outcome writes and attempt audit as
/// the SQL implementation, under one lock so the unit tests see the same
/// serialization the database gives the real one.
/// </summary>
internal class OutboxRepositoryMoq : Mock<IOutboxRepository>, IUnitLevelService
{
    private readonly object gate = new();

    public List<OutboxEntity> Data { get; } = [];

    public List<OutboxAttemptEntity> Attempts { get; } = [];

    private int next_id = 1;

    public OutboxRepositoryMoq()
    {
        Setup(x => x.Enqueue(It.IsAny<OutboxEffectKind>(), It.IsAny<int>(), It.IsAny<int>()))
            .Returns((OutboxEffectKind kind, int source_id, int destination_id) =>
                Task.FromResult(Enqueue(kind, source_id, destination_id)));

        Setup(x => x.ClaimNextDue(It.IsAny<DateTime>(), It.IsAny<TimeSpan>()))
            .Returns((DateTime now, TimeSpan lease) => Task.FromResult(ClaimNextDue(now, lease)));

        Setup(x => x.MarkApplied(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<byte>(), It.IsAny<DateTime>()))
            .Returns((int id, int run, byte attempt, DateTime at) =>
            {
                MarkOutcome(id, run, attempt, OutboxStatus.Applied, at);
                return Task.CompletedTask;
            });

        Setup(x => x.MarkRetry(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<byte>(), It.IsAny<OutboxAttemptOutcome>(),
                It.IsAny<string?>(), It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .Returns((int id, int run, byte attempt, OutboxAttemptOutcome outcome, string? reason, DateTime next_due, DateTime at) =>
            {
                MarkOutcome(id, run, attempt, OutboxStatus.Pending, at, next_due, outcome, reason);
                return Task.CompletedTask;
            });

        Setup(x => x.MarkFailed(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<byte>(), It.IsAny<OutboxAttemptOutcome>(),
                It.IsAny<string?>(), It.IsAny<DateTime>()))
            .Returns((int id, int run, byte attempt, OutboxAttemptOutcome outcome, string? reason, DateTime at) =>
            {
                MarkOutcome(id, run, attempt, OutboxStatus.Failed, at, outcome: outcome, reason: reason);
                return Task.CompletedTask;
            });

        Setup(x => x.Reactivate(It.IsAny<int>()))
            .Returns((int id) => Task.FromResult(Reactivate(id)));

        Setup(x => x.Close(It.IsAny<int>(), It.IsAny<string>()))
            .Returns((int id, string reason) => Task.FromResult(Close(id, reason)));

        Setup(x => x.GetById(It.IsAny<int>()))
            .Returns((int id) => Task.FromResult(Find(id)));

        Setup(x => x.GetAttempts(It.IsAny<int>()))
            .Returns((int outbox_id) => Task.FromResult(Attempts.Where(a => a.OutboxId == outbox_id).ToList()));
    }

    public OutboxEntity Enqueue(OutboxEffectKind kind, int source_id, int destination_id)
    {
        lock (gate)
        {
            var existing = Data.FirstOrDefault(item =>
                item.Kind == kind && item.SourceId == source_id && item.DestinationId == destination_id);

            if (existing == null)
            {
                existing = new OutboxEntity
                {
                    Id = next_id++,
                    Kind = kind,
                    SourceId = source_id,
                    DestinationId = destination_id,
                };

                Data.Add(existing);
            }
            else if (existing.Status is OutboxStatus.Applied or OutboxStatus.Failed or OutboxStatus.Closed)
            {
                // a terminal item is reset for a new run (Docs/56 D8)
                existing.Status = OutboxStatus.Pending;
                existing.Run += 1;
                existing.Attempts = 0;
                existing.NextDueAt = null;
                existing.AppliedAt = null;
                existing.Reason = null;
            }

            return existing;
        }
    }

    public OutboxEntity? ClaimNextDue(DateTime now, TimeSpan lease)
    {
        lock (gate)
        {
            var claim = Data
                .Where(item => (item.Status == OutboxStatus.Pending && (item.NextDueAt == null || item.NextDueAt <= now))
                               || (item.Status == OutboxStatus.Running && item.NextDueAt <= now))
                .OrderBy(item => item.Id)
                .FirstOrDefault();

            if (claim == null)
            {
                return null;
            }

            claim.Status = OutboxStatus.Running;
            claim.Attempts += 1;
            claim.NextDueAt = now.Add(lease);

            return claim;
        }
    }

    private void MarkOutcome(int id, int run, byte attempt, OutboxStatus to, DateTime at,
        DateTime? next_due = null, OutboxAttemptOutcome outcome = OutboxAttemptOutcome.Succeeded, string? reason = null)
    {
        lock (gate)
        {
            var item = Find(id);

            // the fence: only the claim that owns this run and attempt writes
            if (item == null || item.Status != OutboxStatus.Running || item.Run != run || item.Attempts != attempt)
            {
                return;
            }

            item.Status = to;
            item.NextDueAt = next_due;
            item.Reason = to == OutboxStatus.Failed ? reason : null;
            item.AppliedAt = to == OutboxStatus.Applied ? at : item.AppliedAt;

            Attempts.Add(new OutboxAttemptEntity
            {
                OutboxId = item.Id,
                Run = run,
                Attempt = attempt,
                Outcome = outcome,
                Reason = reason,
                At = at,
            });
        }
    }

    private bool Reactivate(int id)
    {
        lock (gate)
        {
            var item = Find(id);

            if (item == null || item.Status != OutboxStatus.Failed)
            {
                return false;
            }

            item.Status = OutboxStatus.Pending;
            item.Run += 1;
            item.Attempts = 0;
            item.NextDueAt = null;
            item.Reason = null;

            return true;
        }
    }

    private bool Close(int id, string reason)
    {
        lock (gate)
        {
            var item = Find(id);

            if (item == null || item.Status == OutboxStatus.Applied)
            {
                return false;
            }

            item.Status = OutboxStatus.Closed;
            item.NextDueAt = null;
            item.Reason = reason;

            return true;
        }
    }

    private OutboxEntity? Find(int id) => Data.FirstOrDefault(item => item.Id == id);

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<OutboxRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<OutboxRepositoryMoq>().Object);
    }
}
