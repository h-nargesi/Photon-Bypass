using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Application.Outbox;
using PhotonBypass.Domain.Outbox;
using PhotonBypass.Domain.Outbox.Entity;
using PhotonBypass.Domain.Outbox.Model;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using Quartz;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Unit coverage of the outbox worker core (Docs/52 §9, Docs/56 D9) with a
/// controlled clock and a fake effect handler: the three-attempt schedule
/// with five-second spacing, terminal failure, Continue reactivation with a
/// fresh run, the ack-lost (Uncertain) retry path, a throwing handler, the
/// unhandled-kind terminal and the idempotent enqueue. The exclusivity and
/// fencing guarantees are covered on the real database by
/// <see cref="Facts.LocalDatabase.OutboxRepositoryTest"/>.
/// </summary>
public class OutboxServiceTest : UnitLevelServiceInitializer
{
    private readonly FakeTimeProvider time = new();

    private readonly FakeEffectHandler handler = new();

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton<IOutboxEffectHandler>(handler);
    }

    [Fact]
    public async Task FailingEffect_RetriesThreeTimesWithFiveSecondSpacing_ThenGoesTerminal()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var outbox_repo = provider.GetRequiredService<IOutboxRepository>();
        var service = provider.GetRequiredService<IOutboxService>();

        handler.Respond = _ => OutboxApplyResult.Failed("router refused");

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 10, 20);

        // attempt 1 — the first attempt runs as soon as the work is dispatched
        (await service.RunDueAsync()).Should().Be(1);
        item.Status.Should().Be(OutboxStatus.Pending);
        item.Attempts.Should().Be(1);
        item.NextDueAt.Should().Be(time.GetUtcNow().UtcDateTime + IOutboxService.RetryDelay);

        // the five-second spacing: nothing is due before the retry time passes
        (await service.RunDueAsync()).Should().Be(0);
        time.Advance(TimeSpan.FromSeconds(4));
        (await service.RunDueAsync()).Should().Be(0);

        // attempt 2
        time.Advance(TimeSpan.FromSeconds(1));
        (await service.RunDueAsync()).Should().Be(1);
        item.Attempts.Should().Be(2);
        item.Status.Should().Be(OutboxStatus.Pending);

        // attempt 3 — the run's attempts are exhausted: terminal failure with
        // its reason; the grant, debit and payment outcome stay committed
        time.Advance(IOutboxService.RetryDelay);
        (await service.RunDueAsync()).Should().Be(1);

        item.Status.Should().Be(OutboxStatus.Failed);
        item.Reason.Should().Be("router refused");
        item.AppliedAt.Should().BeNull();

        // the worker restart never resets the limit: the terminal state
        // persists and automatic dispatch respects it
        time.Advance(TimeSpan.FromMinutes(10));
        (await service.RunDueAsync()).Should().Be(0);

        var attempts = await outbox_repo.GetAttempts(item.Id);

        attempts.Should().HaveCount(3);
        attempts.Should().OnlyContain(attempt =>
            attempt.Run == 1 && attempt.Outcome == OutboxAttemptOutcome.Failed && attempt.Reason == "router refused");

        handler.Seen.Should().HaveCount(3);
    }

    [Fact]
    public async Task SucceededEffect_AppliesOnce_AndStampsAppliedAt()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var outbox_repo = provider.GetRequiredService<IOutboxRepository>();
        var service = provider.GetRequiredService<IOutboxService>();

        handler.Respond = _ => OutboxApplyResult.Succeeded;

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 11, 21);

        (await service.RunDueAsync()).Should().Be(1);

        item.Status.Should().Be(OutboxStatus.Applied);
        item.AppliedAt.Should().Be(time.GetUtcNow().UtcDateTime);
        item.NextDueAt.Should().BeNull();

        // an applied item never re-enters the queue
        time.Advance(TimeSpan.FromMinutes(10));
        (await service.RunDueAsync()).Should().Be(0);

        handler.Seen.Should().ContainSingle();

        (await outbox_repo.GetAttempts(item.Id))
            .Should().ContainSingle(attempt => attempt.Outcome == OutboxAttemptOutcome.Succeeded);
    }

    [Fact]
    public async Task UncertainAcknowledgement_RetriesLikeAFailure_AndRecordsTheAudit()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var outbox_repo = provider.GetRequiredService<IOutboxRepository>();
        var service = provider.GetRequiredService<IOutboxService>();

        handler.Respond = _ => OutboxApplyResult.Uncertain("ack lost");

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 12, 22);

        (await service.RunDueAsync()).Should().Be(1);

        // an uncertain outcome is not confirmed: the item returns to Pending
        // with the retry spacing, and the audit row says the ack was lost
        item.Status.Should().Be(OutboxStatus.Pending);
        item.NextDueAt.Should().Be(time.GetUtcNow().UtcDateTime + IOutboxService.RetryDelay);

        (await outbox_repo.GetAttempts(item.Id))
            .Should().ContainSingle(attempt => attempt.Outcome == OutboxAttemptOutcome.Uncertain);
    }

    [Fact]
    public async Task Reactivation_StartsANewRunWithFreshAttempts_AndKeepsTheRunHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var outbox_repo = provider.GetRequiredService<IOutboxRepository>();
        var service = provider.GetRequiredService<IOutboxService>();

        var responses = new Queue<OutboxApplyResult>(
        [
            OutboxApplyResult.Failed("first"),
            OutboxApplyResult.Failed("second"),
            OutboxApplyResult.Failed("third"),
            OutboxApplyResult.Succeeded,
        ]);

        handler.Respond = _ => responses.Dequeue();

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 13, 23);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            (await service.RunDueAsync()).Should().Be(1);

            if (attempt < 3)
            {
                time.Advance(IOutboxService.RetryDelay);
            }
        }

        item.Status.Should().Be(OutboxStatus.Failed);

        // Continue: the same work item is reactivated for a new run
        (await service.Reactivate(item.Id)).Should().BeTrue();

        item.Status.Should().Be(OutboxStatus.Pending);
        item.Run.Should().Be(2);
        item.Attempts.Should().Be(0);
        item.Reason.Should().BeNull();

        (await service.RunDueAsync()).Should().Be(1);

        item.Status.Should().Be(OutboxStatus.Applied);
        item.Run.Should().Be(2);

        var attempts = await outbox_repo.GetAttempts(item.Id);

        attempts.Should().HaveCount(4);
        attempts.Count(attempt => attempt.Run == 1).Should().Be(3);
        attempts.Count(attempt => attempt.Run == 2 && attempt.Outcome == OutboxAttemptOutcome.Succeeded).Should().Be(1);

        // reactivation is refused outside the terminal-failed state
        (await service.Reactivate(item.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task ThrowingHandler_BecomesAFailedAttemptWithTheMessage()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var outbox_repo = provider.GetRequiredService<IOutboxRepository>();
        var service = provider.GetRequiredService<IOutboxService>();

        handler.Respond = _ => throw new InvalidOperationException("boom");

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 14, 24);

        (await service.RunDueAsync()).Should().Be(1);

        item.Status.Should().Be(OutboxStatus.Pending);
        item.Attempts.Should().Be(1);

        (await outbox_repo.GetAttempts(item.Id))
            .Should().ContainSingle(attempt => attempt.Outcome == OutboxAttemptOutcome.Failed && attempt.Reason == "boom");
    }

    [Fact]
    public async Task UnhandledKind_GoesTerminalImmediatelyWithTheReason()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var service = scope.ServiceProvider.GetRequiredService<IOutboxService>();

        // nothing answers GrantApplication anymore (Docs/56 D10: an unhandled
        // kind is a programming error, never a silent skip)
        handler.Kind = (OutboxEffectKind)99;

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 15, 25);

        (await service.RunDueAsync()).Should().Be(1);

        item.Status.Should().Be(OutboxStatus.Failed);
        item.Reason.Should().Contain("No effect handler is registered");

        handler.Seen.Should().BeEmpty();
    }

    [Fact]
    public async Task Enqueue_IsIdempotentWhileOpen_AndResetsATerminalItemForANewRun()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var service = provider.GetRequiredService<IOutboxService>();

        handler.Respond = _ => OutboxApplyResult.Succeeded;

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 16, 26);

        // an open item is returned unchanged — an idempotent dispatch
        (await service.Enqueue(OutboxEffectKind.GrantApplication, 16, 26)).Should().BeSameAs(item);

        item.Status.Should().Be(OutboxStatus.Pending);
        item.Run.Should().Be(1);

        // apply it, then dispatch the same work key again: the terminal item
        // is reset for a new run (a re-push of the same grant)
        (await service.RunDueAsync()).Should().Be(1);

        var reissued = await service.Enqueue(OutboxEffectKind.GrantApplication, 16, 26);

        reissued.Should().BeSameAs(item);
        item.Status.Should().Be(OutboxStatus.Pending);
        item.Run.Should().Be(2);
        item.Attempts.Should().Be(0);
        item.AppliedAt.Should().BeNull();
    }

    [Fact]
    public void OutboxWorker_IsRegisteredAsNonConcurrentFiveSecondQuartzJob()
    {
        typeof(OutboxWorker).GetCustomAttribute<DisallowConcurrentExecutionAttribute>().Should().NotBeNull();

        OutboxWorker.IntervalSeconds.Should().Be(5);
        OutboxWorker.StartDelaySeconds.Should().Be(5);

        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

        OutboxWorker.FirstFireAt(now).Should().Be(now.AddSeconds(5));
    }

    private sealed class FakeEffectHandler : IOutboxEffectHandler
    {
        public OutboxEffectKind Kind { get; set; } = OutboxEffectKind.GrantApplication;

        /// <summary>The claimed items the handler saw, in order.</summary>
        public List<OutboxEntity> Seen { get; } = [];

        public Func<OutboxEntity, OutboxApplyResult>? Respond { get; set; }

        public Task<OutboxApplyResult> ApplyAsync(OutboxEntity item, CancellationToken cancellation)
        {
            Seen.Add(item);

            return Task.FromResult(Respond?.Invoke(item) ?? OutboxApplyResult.Succeeded);
        }
    }

    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

        public void Advance(TimeSpan span)
        {
            now += span;
        }

        public override DateTimeOffset GetUtcNow() => now;
    }
}
