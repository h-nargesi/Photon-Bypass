using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Plan.Timeline;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockOutSource;
using PhotonBypass.Test.Mock.MockServerBridge;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Docs/50 phase 7 (D8/D13): the transition service stamps what the timeline already knows.
/// A queued grant that reached the head is stamped <c>Active</c> with the start the engine
/// observed (and a waiting first-auth grant's deadline is counted from that moment); a grant
/// the timeline shows ended or expired is stamped terminal; an ordinary grant that starts
/// notifies its owner. Only the transition's own columns are written, and only when a
/// transition happened.
/// </summary>
public class GrantTransitionServiceTest : UnitLevelServiceInitializer
{
    private const int AccountId = 2;

    private static long Gig => StaticValues.BytesInGigLong;

    private static RenewalEntity Row(int id, RenewalState state, int days, long traffic, DateTime created,
        bool first_auth = false, short? deadline_days = null, DateTime? deadline = null) => new()
    {
        Id = id,
        VpnAccountId = AccountId,
        State = state,
        // a grant already at the head was pushed when it got there; its offset is zero
        AppliedAt = state == RenewalState.Active ? created : null,
        UsageAtStart = state == RenewalState.Active ? 0 : null,
        SimultaneousUser = 1,
        TimeLimitInDays = (short)days,
        TrafficLimit = traffic,
        WalletDebit = 90000 + id,
        Created = created,
        FirstAuth = first_auth,
        ActivationDeadlineDays = deadline_days,
        ExpirationDate = deadline,
    };

    /// <summary>Points the working set and the timeline at the account, and keeps the view row's merged remaining at <paramref name="traffic_left"/>.</summary>
    private static void Arrange(IServiceScope scope, List<RenewalEntity> rows, long traffic_used = 0)
    {
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        // the rows live in the mock's store, so the stamp write lands on the very
        // instances the test asserts on
        renewal_moq.Data.AddRange(rows);
        renewal_moq.Setup(repo => repo.GetLiveGrantAccountIds()).ReturnsAsync([AccountId]);

        // the batched timeline read answers this account's rows alone — the fixture's
        // legacy row of the account (an unlimited head) stays out of the scenarios
        renewal_moq.Setup(repo => repo.GetByAccountIds(It.IsAny<IEnumerable<int>>())).ReturnsAsync(rows);

        // the single-account read (the service's batch is the call above) — used by
        // the fresh per-request evaluation the last scenario asserts through
        renewal_moq.Setup(repo => repo.GetTimelineByAccount(AccountId)).ReturnsAsync(rows);

        // the Radius fixture reads the view: the account's cumulative usage is the
        // sequential grant's usage here (its offset is zero)
        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>().Data[AccountId].TrafficUsed = traffic_used;
    }

    [Fact]
    public async Task Run_AQueuedGrantThatReachedTheHead_IsStampedActiveWithItsStart_AndTheOwnerIsTold()
    {
        using var scope = App.Services.CreateScope();

        // the first grant's 30 days are over (bought 40 days ago); the second was
        // queued behind it five days ago and runs from its own purchase
        var first = Row(900, RenewalState.Active, 30, 50 * Gig, DateTime.Now.AddDays(-40));
        var second = Row(901, RenewalState.Queued, 30, 50 * Gig, DateTime.Now.AddDays(-5));
        Arrange(scope, [first, second]);

        var mail_subjects = new List<string>();
        scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>().OnSend += mail => mail_subjects.Add(mail.Subject);

        await scope.ServiceProvider.GetRequiredService<IGrantTransitionService>().Run();

        first.State.Should().Be(RenewalState.Consumed, "the first grant ended by time");
        first.StartAt.Should().BeCloseTo(DateTime.Now.AddDays(-40), TimeSpan.FromSeconds(1));

        second.State.Should().Be(RenewalState.Active);
        second.StartAt.Should().BeCloseTo(DateTime.Now.AddDays(-5), TimeSpan.FromSeconds(1), "a grant never starts before its purchase — nor after it");

        // D13: the owner is told the next grant started (the account's warning channel)
        mail_subjects.Should().Contain(subject => subject.StartsWith("شروع پلن بعدی"));

        var history = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>().Data;

        history.Should().ContainSingle(row => row.Title == "شروع پلن بعدی" && row.VpnAccountId == AccountId);
    }

    [Fact]
    public async Task Run_NothingMoved_WritesNothing()
    {
        using var scope = App.Services.CreateScope();

        Arrange(scope, [Row(900, RenewalState.Active, 30, 50 * Gig, DateTime.Now.AddDays(-3))]);

        await scope.ServiceProvider.GetRequiredService<IGrantTransitionService>().Run();

        // a run that finds no transition touches no row — the usage writer on the
        // same table never meets a needless write
        scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Verify(repo => repo.StampGrants(It.IsAny<IEnumerable<GrantStamp>>()), Times.Never);

        // the push rule still runs (a retry of an earlier failed push); the head here was
        // applied already, so nothing is pushed again
        scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>()
            .Verify(repo => repo.MarkApplied(It.IsAny<int>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task Run_FirstAuthGrantPromotedEarly_ItsDeadlineCountsFromTheActualStart()
    {
        using var scope = App.Services.CreateScope();

        // the first grant ran out of traffic five days in; the first-auth grant queued
        // behind it was sold with a deadline counted from the PREDICTED end (25 days out)
        var first = Row(900, RenewalState.Active, 30, 50 * Gig, DateTime.Now.AddDays(-5));
        var waiting = Row(901, RenewalState.Queued, 30, 50 * Gig, DateTime.Now.AddDays(-4),
            first_auth: true, deadline_days: 14, deadline: DateTime.Now.AddDays(25));

        // the account consumed the first grant's whole quota: it is spent
        Arrange(scope, [first, waiting], traffic_used: 50 * Gig);

        var mail_subjects = new List<string>();
        scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>().OnSend += mail => mail_subjects.Add(mail.Subject);

        await scope.ServiceProvider.GetRequiredService<IGrantTransitionService>().Run();

        first.State.Should().Be(RenewalState.Consumed, "it ended by traffic — the remainder of its time is forfeited (D2)");

        // D8: the waiting grant reaches the head NOW and its deadline counts from now
        waiting.State.Should().Be(RenewalState.Active);
        waiting.StartAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(1));
        waiting.ExpirationDate.Should().BeCloseTo(DateTime.Now.AddDays(14), TimeSpan.FromSeconds(1));

        // a waiting first-auth grant has not started — no next-grant notice yet
        mail_subjects.Should().BeEmpty();
    }

    [Fact]
    public async Task Run_DeadlinePassedUnused_TheGrantIsExpired_AndTheNextOneStarts()
    {
        using var scope = App.Services.CreateScope();

        var first = Row(900, RenewalState.Active, 10, 50 * Gig, DateTime.Now.AddDays(-30));
        var expired = Row(901, RenewalState.Queued, 30, 50 * Gig, DateTime.Now.AddDays(-28),
            first_auth: true, deadline_days: 14, deadline: DateTime.Now.AddDays(-2));
        var next = Row(902, RenewalState.Queued, 20, 20 * Gig, DateTime.Now.AddDays(-20));

        Arrange(scope, [first, expired, next]);

        await scope.ServiceProvider.GetRequiredService<IGrantTransitionService>().Run();

        first.State.Should().Be(RenewalState.Consumed);
        expired.State.Should().Be(RenewalState.Expired, "the activation deadline passed without a session (D8)");

        next.State.Should().Be(RenewalState.Active);
        // it waited for the head to open: its window runs from the moment the deadline
        // passed, not from its purchase eighteen days earlier
        next.StartAt.Should().BeCloseTo(expired.ExpirationDate!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task EvaluateAccount_AfterAStamp_KeepsThePromotedGrantWindow()
    {
        using var scope = App.Services.CreateScope();

        // a grant promoted by its predecessor's TRAFFIC end: without a stamped start the
        // engine dates that boundary at "now" and the promoted window would slide forward
        // with every evaluation. With the observed start on the row it is fixed.
        var stamped_start = DateTime.Now.AddDays(-10);
        var spent = Row(900, RenewalState.Consumed, 30, 50 * Gig, DateTime.Now.AddDays(-40));
        var promoted = Row(901, RenewalState.Active, 30, 50 * Gig, DateTime.Now.AddDays(-25));
        promoted.StartAt = stamped_start;
        promoted.AppliedAt = stamped_start;
        promoted.UsageAtStart = 0;
        spent.StartAt = DateTime.Now.AddDays(-40);

        Arrange(scope, [spent, promoted]);

        var evaluation = await scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>().EvaluateAccount(AccountId);

        evaluation.Current!.Id.Should().Be(901);
        evaluation.Current.StartAt.Should().Be(stamped_start);
        evaluation.Current.EndAt.Should().BeCloseTo(stamped_start.AddDays(30), TimeSpan.FromSeconds(1));
        evaluation.QueuedCount.Should().Be(0);
    }
}
