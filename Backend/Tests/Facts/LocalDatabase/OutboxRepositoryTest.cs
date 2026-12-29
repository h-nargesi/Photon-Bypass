using Dapper;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Application.Outbox;
using PhotonBypass.Domain.Outbox;
using PhotonBypass.Domain.Outbox.Entity;
using PhotonBypass.Domain.Outbox.Model;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the outbox storage guarantees (Docs/52 §9,
/// Docs/56 D8): the exclusive claim under concurrent workers, the fenced
/// outcome that drops a superseded attempt, the dead-claim lease reclaim, the
/// atomic upsert on the work key, the Continue/close guards, and the worker
/// core wiring end to end. The schedule itself is unit-covered
/// (<see cref="Application.OutboxServiceTest"/>).
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class OutboxRepositoryTest : OutSourceLevelServiceInitializer
{
    /// <summary>Private catalog — the outbox rows need no seed data.</summary>
    private const string TestPackage = "OutboxDb";

    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(60);

    private static DateTime UtcNow => DateTime.UtcNow;

    [Fact]
    public async Task ConcurrentClaims_ExactlyOneWorkerOwnsTheItem()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);
        await ResetOutboxAsync(scope);

        var repo = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var item = await repo.Enqueue(OutboxEffectKind.GrantApplication, 1, 2);

        // each scope is one worker: its repository holds its own connection
        // (one scoped connection serializes — no MARS), so the concurrent
        // claims truly race on the database (Register on a scope routes its
        // connection to the class catalog)
        using var scope_b = App.Services.CreateScope();
        using var scope_c = App.Services.CreateScope();

        await scope_b.Register<LocalDatabaseInitializer>(TestPackage, this);
        await scope_c.Register<LocalDatabaseInitializer>(TestPackage, this);

        var repo_b = scope_b.ServiceProvider.GetRequiredService<IOutboxRepository>();
        var repo_c = scope_c.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var now = UtcNow;

        var claims = await Task.WhenAll(
            repo.ClaimNextDue(now, Lease),
            repo_b.ClaimNextDue(now, Lease),
            repo_c.ClaimNextDue(now, Lease));

        var owners = claims.Where(claim => claim != null).ToList();

        owners.Should().HaveCount(1);
        owners[0]!.Id.Should().Be(item.Id);
        owners[0]!.Status.Should().Be(OutboxStatus.Running);
        owners[0]!.Attempts.Should().Be(1);

        (await repo.GetById(item.Id))!.Status.Should().Be(OutboxStatus.Running);
    }

    [Fact]
    public async Task FencedOutcome_ASupersededAttemptWritesNothing()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);
        await ResetOutboxAsync(scope);

        var repo = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var item = await repo.Enqueue(OutboxEffectKind.GrantApplication, 3, 4);

        // worker A claims the item, then dies mid-attempt: its lease expires
        var claim_a = await repo.ClaimNextDue(UtcNow, Lease);

        claim_a.Should().NotBeNull();
        claim_a!.Attempts.Should().Be(1);

        await ExpireLeaseAsync(scope, item.Id);

        // worker B reclaims (the reclaim counts as A's attempt) and confirms
        var claim_b = await repo.ClaimNextDue(UtcNow, Lease);

        claim_b.Should().NotBeNull();
        claim_b!.Attempts.Should().Be(2);

        // A's late success arrives after its claim was superseded: the fence
        // (run + attempt) drops it — no state change, no audit row
        await repo.MarkApplied(item.Id, claim_a.Run, claim_a.Attempts, UtcNow);

        var after_superseded = await repo.GetById(item.Id);

        after_superseded!.Status.Should().Be(OutboxStatus.Running);
        (await repo.GetAttempts(item.Id)).Should().BeEmpty();

        // B's confirmation lands and is the only recorded attempt
        await repo.MarkApplied(item.Id, claim_b.Run, claim_b.Attempts, UtcNow);

        var applied = await repo.GetById(item.Id);

        applied!.Status.Should().Be(OutboxStatus.Applied);
        applied.AppliedAt.Should().NotBeNull();

        var attempts = await repo.GetAttempts(item.Id);

        attempts.Should().ContainSingle(attempt => attempt.Attempt == claim_b.Attempts
                                                   && attempt.Outcome == OutboxAttemptOutcome.Succeeded);
    }

    [Fact]
    public async Task MarkRetry_HonorsTheNextDueTime()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);
        await ResetOutboxAsync(scope);

        var repo = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var item = await repo.Enqueue(OutboxEffectKind.GrantApplication, 5, 6);
        var claim = await repo.ClaimNextDue(UtcNow, Lease);

        var next_due = UtcNow.AddSeconds(5);

        await repo.MarkRetry(item.Id, claim!.Run, claim.Attempts, OutboxAttemptOutcome.Failed, "retry me", next_due, UtcNow);

        // not due before the retry time passes
        (await repo.ClaimNextDue(next_due.AddSeconds(-1), Lease)).Should().BeNull();

        // due after the retry time — the retry is the second attempt. (The
        // exact boundary is not asserted: a DateTime parameter marshals as
        // the 3.33ms datetime type, whose column write rounds while the
        // comparison truncates — one 100ns tick can separate them.)
        var retry = await repo.ClaimNextDue(next_due.AddSeconds(1), Lease);

        retry.Should().NotBeNull();
        retry!.Attempts.Should().Be(2);

        (await repo.GetAttempts(item.Id))
            .Should().ContainSingle(attempt => attempt.Outcome == OutboxAttemptOutcome.Failed && attempt.Reason == "retry me");
    }

    [Fact]
    public async Task ConcurrentEnqueue_KeepsOneRowPerWorkKey()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);
        await ResetOutboxAsync(scope);

        var repo = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

        using var scope_b = App.Services.CreateScope();
        await scope_b.Register<LocalDatabaseInitializer>(TestPackage, this);
        var repo_b = scope_b.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var enqueued = await Task.WhenAll(
            repo.Enqueue(OutboxEffectKind.GrantApplication, 7, 8),
            repo_b.Enqueue(OutboxEffectKind.GrantApplication, 7, 8));

        enqueued[0].Id.Should().Be(enqueued[1].Id);
        enqueued[0].Run.Should().Be(1);

        var connection = Connection(scope);

        (await connection.ExecuteScalarAsync<int>("select count(*) from Outbox")).Should().Be(1);
    }

    [Fact]
    public async Task ReactivateAndClose_FollowTheirGuards()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);
        await ResetOutboxAsync(scope);

        var repo = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var item = await repo.Enqueue(OutboxEffectKind.GrantApplication, 9, 10);

        // reactivation is refused outside the terminal-failed state
        (await repo.Reactivate(item.Id)).Should().BeFalse();

        // three failed attempts end the run terminally
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var claim = await repo.ClaimNextDue(UtcNow, Lease);

            claim.Should().NotBeNull();
            claim!.Attempts.Should().Be((byte)attempt);

            if (attempt < 3)
            {
                await repo.MarkRetry(item.Id, claim.Run, claim.Attempts, OutboxAttemptOutcome.Failed, "no", UtcNow, UtcNow);
            }
            else
            {
                await repo.MarkFailed(item.Id, claim.Run, claim.Attempts, OutboxAttemptOutcome.Failed, "terminal", UtcNow);
            }
        }

        var failed = await repo.GetById(item.Id);

        failed!.Status.Should().Be(OutboxStatus.Failed);
        failed.Reason.Should().Be("terminal");
        (await repo.GetAttempts(item.Id)).Should().HaveCount(3);

        // close is refused on an applied item only — a failed item closes
        (await repo.Close(item.Id, "superseded")).Should().BeTrue();

        var closed = await repo.GetById(item.Id);

        closed!.Status.Should().Be(OutboxStatus.Closed);
        closed.Reason.Should().Be("superseded");

        // and reactivation restarts a failed (not closed) item for a new run
        var other = await repo.Enqueue(OutboxEffectKind.GrantApplication, 11, 12);
        var claim_other = await repo.ClaimNextDue(UtcNow, Lease);

        await repo.MarkFailed(other.Id, claim_other!.Run, claim_other.Attempts, OutboxAttemptOutcome.Failed, "done", UtcNow);

        (await repo.Reactivate(other.Id)).Should().BeTrue();

        var reactivated = await repo.GetById(other.Id);

        reactivated!.Status.Should().Be(OutboxStatus.Pending);
        reactivated.Run.Should().Be(2);
        reactivated.Attempts.Should().Be(0);
        reactivated.Reason.Should().BeNull();
    }

    [Fact]
    public async Task RunDue_OnTheRealDatabase_TerminatesAnUnhandledKind()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);
        await ResetOutboxAsync(scope);

        // no effect handler is registered in this host (Phase 3 wires the
        // grant-application handler): the item must reach a terminal,
        // well-reasoned failure — never a silent skip or an endless loop
        var service = scope.ServiceProvider.GetRequiredService<IOutboxService>();

        var item = await service.Enqueue(OutboxEffectKind.GrantApplication, 13, 14);

        var processed = await service.RunDueAsync();

        processed.Should().Be(1);

        var terminal = await scope.ServiceProvider.GetRequiredService<IOutboxRepository>().GetById(item.Id);

        terminal!.Status.Should().Be(OutboxStatus.Failed);
        terminal.Reason.Should().Contain("No effect handler is registered");

        // terminal items leave the due queue for good
        (await service.RunDueAsync()).Should().Be(0);
    }

    private static System.Data.IDbConnection Connection(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;

    /// <summary>
    /// The class catalog is initialized once and shared by the sequential
    /// tests: each test starts from an empty outbox so the oldest-first claim
    /// of one test can never pick up another test's leftover row (the attempt
    /// rows cascade away with their items).
    /// </summary>
    private static async Task ResetOutboxAsync(IServiceScope scope)
    {
        await Connection(scope).ExecuteAsync("delete from Outbox");
    }

    private static async Task ExpireLeaseAsync(IServiceScope scope, int id)
    {
        await Connection(scope).ExecuteAsync(
            "update Outbox set NextDueAt = @past where Id = @id",
            new { id, past = UtcNow.AddSeconds(-1) });
    }
}
