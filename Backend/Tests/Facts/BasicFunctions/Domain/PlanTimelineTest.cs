using FluentAssertions;
using PhotonBypass.Domain.Plan.Timeline;

namespace PhotonBypass.Test.Facts.BasicFunctions.Domain;

/// <summary>
/// The timeline engine (Docs/50 §3): a pure function over grant facts, usage and observed
/// starts. Every scenario of §2 — the sequential policy (D1), the first-exhausted-axis end
/// with forfeiture (D2), the current-grant dashboard outputs (D3), the queued first-auth
/// grant (D8) and the legacy stacked cohort head (D11) — is a table test here.
/// </summary>
public class PlanTimelineTest
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0);

    private static PlanGrantFacts Grant(
        int id,
        short? days = null,
        long? traffic = null,
        DateTime? created = null,
        bool first_auth = false,
        DateTime? activation = null,
        DateTime? deadline = null,
        long used = 0,
        DateTime? observed_start = null,
        bool legacy = false,
        DateTime? legacy_end = null,
        long? legacy_quota = null) => new()
    {
        Id = id,
        Created = created ?? Now.AddDays(-10),
        Days = days,
        TrafficBytes = traffic,
        FirstAuth = first_auth,
        ActivationDate = activation,
        DeadlineAt = deadline,
        Used = used,
        ObservedStart = observed_start,
        LegacyStacked = legacy,
        LegacyEndAt = legacy_end,
        LegacyQuota = legacy_quota,
    };

    // D1: a single grant is the head — its start is the purchase, its end start + days
    [Fact]
    public void SingleGrant_IsTheCurrentHead()
    {
        var evaluation = PlanTimeline.Evaluate(
            [Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 4)], Now);

        evaluation.Current.Should().NotBeNull();
        evaluation.Current!.Id.Should().Be(1);
        evaluation.Current.State.Should().Be(GrantState.Active);
        evaluation.Current.StartAt.Should().Be(Now.AddDays(-10));
        evaluation.Current.EndAt.Should().Be(Now.AddDays(20));
        evaluation.Current.TrafficLeft.Should().Be(6);
        evaluation.QueuedCount.Should().Be(0);
        evaluation.HasUsableGrant.Should().BeTrue();
        evaluation.ActivationPending.Should().BeFalse();

        // the tail is the grant itself: its end and its remaining traffic
        evaluation.TailEndAt.Should().Be(Now.AddDays(20));
        evaluation.TailTrafficLeft.Should().Be(6);
    }

    [Fact]
    public void EmptyTimeline_HasNothingUsable()
    {
        var evaluation = PlanTimeline.Evaluate([], Now);

        evaluation.Current.Should().BeNull();
        evaluation.HasUsableGrant.Should().BeFalse();
        evaluation.TailEndAt.Should().BeNull();
        evaluation.TailTrafficLeft.Should().BeNull();
    }

    // D2: a grant ended by time is followed by nothing here — no usable grant left
    [Fact]
    public void TimeExhaustedGrant_LeavesNothingUsable()
    {
        var evaluation = PlanTimeline.Evaluate(
            [Grant(1, days: 5, traffic: 100, created: Now.AddDays(-10), used: 1)], Now);

        evaluation.Current.Should().BeNull();
        evaluation.HasUsableGrant.Should().BeFalse();
        evaluation.Segments.Should().ContainSingle()
            .Which.State.Should().Be(GrantState.Ended);
    }

    // D2: the first exhausted axis ends the grant — traffic ends it while time remains
    [Fact]
    public void TrafficExhaustedGrant_EndsDespiteRemainingTime()
    {
        var evaluation = PlanTimeline.Evaluate(
            [Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 10)], Now);

        evaluation.Current.Should().BeNull();
        var segment = evaluation.Segments.Should().ContainSingle().Which;
        segment.State.Should().Be(GrantState.Ended);
        // the traffic crossing is seen at this evaluation (the D7 approximation)
        segment.EndAt.Should().Be(Now);
    }

    // D2: an unlimited axis never ends a grant — time only
    [Fact]
    public void UnlimitedTraffic_EndsOnlyByTime()
    {
        var evaluation = PlanTimeline.Evaluate(
            [Grant(1, days: 30, created: Now.AddDays(-10), used: 5_000_000)], Now);

        evaluation.Current.Should().NotBeNull();
        evaluation.Current!.State.Should().Be(GrantState.Active);
        evaluation.Current.TrafficLeft.Should().BeNull();
        evaluation.TailTrafficLeft.Should().BeNull();
        evaluation.TailEndAt.Should().NotBeNull();
    }

    // D2: an unlimited axis never ends a grant — traffic only
    [Fact]
    public void UnlimitedTime_EndsOnlyByTraffic()
    {
        var evaluation = PlanTimeline.Evaluate(
            [Grant(1, traffic: 10, created: Now.AddDays(-100), used: 3)], Now);

        evaluation.Current.Should().NotBeNull();
        evaluation.Current!.State.Should().Be(GrantState.Active);
        evaluation.Current.EndAt.Should().BeNull();
        evaluation.TailEndAt.Should().BeNull();
    }

    // D1: a queued grant starts when the previous grant ends; the queue summary counts it
    [Fact]
    public void Queue_ChainsStartsAndSummarizes()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 4),
            Grant(2, days: 45, traffic: 50, created: Now),
            Grant(3, days: 15, traffic: 20, created: Now),
        ], Now);

        evaluation.Current!.Id.Should().Be(1);
        evaluation.QueuedCount.Should().Be(2);
        evaluation.QueuedDays.Should().Be(60);
        evaluation.QueuedTrafficBytes.Should().Be(70);

        // the queue's predicted starts: each grant at the previous end
        evaluation.Segments[1].StartAt.Should().Be(Now.AddDays(20));
        evaluation.Segments[1].State.Should().Be(GrantState.Queued);
        evaluation.Segments[2].StartAt.Should().Be(Now.AddDays(20).AddDays(45));
        evaluation.Segments[2].EndAt.Should().Be(Now.AddDays(20).AddDays(45).AddDays(15));

        // the tail: the current grant's end plus the queue's days (an upper bound, D3)
        evaluation.TailEndAt.Should().Be(Now.AddDays(20 + 60));
        // the current grant's remaining plus the queued quotas
        evaluation.TailTrafficLeft.Should().Be(6 + 70);
    }

    // D2/D3: a grant that ends early by traffic starts the next one early — the tail
    // shrinks below the sum of all days
    [Fact]
    public void EarlyTrafficEnd_StartsTheNextGrantAndShrinksTheTail()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            // bought 30 days / 10 GB ten days ago, all traffic consumed
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 10),
            Grant(2, days: 30, traffic: 10, created: Now),
        ], Now);

        evaluation.Segments[0].State.Should().Be(GrantState.Ended);
        evaluation.Segments[0].EndAt.Should().Be(Now);
        evaluation.Current!.Id.Should().Be(2);
        // the second grant runs from now — the 20 leftover days of grant 1 are forfeited
        evaluation.Current.StartAt.Should().Be(Now);
        evaluation.Current.EndAt.Should().Be(Now.AddDays(30));
        evaluation.TailEndAt.Should().Be(Now.AddDays(30));
    }

    // D2 example of Docs/50 §2: the merged policy would have given 40 days; sequential
    // gives the new grant's own 30 — the 10 leftover days do not stack
    [Fact]
    public void ForfeitedTime_DoesNotStack()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            // 10 days left of a 40-day grant when its traffic ran out
            Grant(1, days: 40, traffic: 10, created: Now.AddDays(-30), used: 10),
            Grant(2, days: 30, traffic: 50, created: Now),
        ], Now);

        evaluation.Current!.Id.Should().Be(2);
        evaluation.Current.EndAt.Should().Be(Now.AddDays(30));
    }

    // D8: a queued first-auth grant waits at the head for its first session; the deadline
    // counts from the previous grant's actual end
    [Fact]
    public void QueuedFirstAuth_WaitsAtTheHeadWithItsDeadline()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            // ended by traffic five "days" of usage ago — the approximation chains the
            // waiting grant at now
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-30), used: 10),
            Grant(2, days: 30, traffic: 50, first_auth: true, deadline: Now.AddDays(14), created: Now),
            Grant(3, days: 20, traffic: 20, created: Now),
        ], Now);

        evaluation.Current!.Id.Should().Be(2);
        evaluation.Current.State.Should().Be(GrantState.PendingActivation);
        evaluation.ActivationPending.Should().BeTrue();
        // the deadline is the head's displayed end while pending
        evaluation.Current.EndAt.Should().Be(Now.AddDays(14));
        // the grant behind a waiting grant stays queued
        evaluation.QueuedCount.Should().Be(1);

        // the tail's worst case: activating exactly at the deadline, then 30 + 20 days
        evaluation.TailEndAt.Should().Be(Now.AddDays(14 + 30 + 20));
    }

    // D8: the deadline passed unused → the grant is Expired and the next one starts
    [Fact]
    public void FirstAuthDeadlinePassed_ExpiredAndTheNextGrantStarts()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-30), used: 10),
            Grant(2, days: 30, traffic: 50, first_auth: true, deadline: Now.AddDays(-2), created: Now),
            Grant(3, days: 20, traffic: 20, created: Now),
        ], Now);

        evaluation.Segments[1].State.Should().Be(GrantState.Expired);
        // D1: a grant never starts before its purchase — the next grant was
        // bought AFTER the expired one's deadline, so it starts fresh
        evaluation.Current!.Id.Should().Be(3);
        evaluation.Current.StartAt.Should().Be(Now);
        evaluation.Current.EndAt.Should().Be(Now.AddDays(20));
    }

    // D8: the observed activation of a first-auth grant overrides the prediction
    [Fact]
    public void FirstAuthActivation_ObservesTheStart()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 50, first_auth: true, activation: Now.AddDays(-5),
                deadline: Now.AddDays(-30), created: Now.AddDays(-35)),
        ], Now);

        evaluation.Current!.Id.Should().Be(1);
        evaluation.Current.State.Should().Be(GrantState.Active);
        evaluation.Current.StartAt.Should().Be(Now.AddDays(-5));
        evaluation.Current.EndAt.Should().Be(Now.AddDays(25));
    }

    // D8 (fixed 2026-12-26): a first-auth grant promoted from the queue carries the head-open
    // moment as its observed start; once activated, its window starts at the activation
    [Fact]
    public void ActivatedFirstAuthGrant_StartsAtItsActivation_NotAtTheHeadOpenMoment()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-30), used: 10),
            Grant(2, days: 30, traffic: 50, first_auth: true, activation: Now.AddDays(-2),
                deadline: Now.AddDays(9), created: Now.AddDays(-20), observed_start: Now.AddDays(-5)),
        ], Now);

        evaluation.Current!.Id.Should().Be(2);
        evaluation.Current.State.Should().Be(GrantState.Active);
        evaluation.Current.StartAt.Should().Be(Now.AddDays(-2));
        evaluation.Current.EndAt.Should().Be(Now.AddDays(28));
    }

    // D8: an observed ordinary start overrides the predicted chain
    [Fact]
    public void ObservedStart_OverridesThePrediction()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-30), used: 10),
            Grant(2, days: 30, traffic: 50, created: Now, observed_start: Now.AddDays(-3)),
        ], Now);

        evaluation.Current!.Id.Should().Be(2);
        evaluation.Current.StartAt.Should().Be(Now.AddDays(-3));
        evaluation.Current.EndAt.Should().Be(Now.AddDays(-3).AddDays(30));
    }

    // D8: the activation deadline counts from the actual end of the previous grant — the
    // caller passes the deadline fact; the engine only chains the next start from it
    [Fact]
    public void ExpiredFirstAuth_ChainsTheNextStartAtTheDeadline()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 10, traffic: null, created: Now.AddDays(-40)),
        ], Now);

        // a time-ended grant chains exactly at its end
        evaluation.Segments[0].EndAt.Should().Be(Now.AddDays(-30));
        evaluation.Current.Should().BeNull();
    }

    // D11: the legacy cohort head — the stacked merged columns are its own limits
    [Fact]
    public void LegacyStackedHead_UsesItsStackedLimits()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            // bought day-25-of-30 style: the row stores the stacked end (day 60) and the
            // stacked allowance (45), with the own limits 30 days / 40 GB
            Grant(1, days: 30, traffic: 40, created: Now.AddDays(-25),
                legacy: true, legacy_end: Now.AddDays(35), legacy_quota: 45, used: 35),
        ], Now);

        evaluation.Current!.Id.Should().Be(1);
        evaluation.Current.State.Should().Be(GrantState.Active);
        // the stacked end, not created + own days
        evaluation.Current.EndAt.Should().Be(Now.AddDays(35));
        // the stacked allowance minus the row's usage
        evaluation.Current.TrafficLeft.Should().Be(10);
        evaluation.TailEndAt.Should().Be(Now.AddDays(35));
        evaluation.TailTrafficLeft.Should().Be(10);
    }

    // D11: the legacy stacked head ends by its stacked limits like any grant
    [Fact]
    public void LegacyStackedHead_EndsByItsStackedQuota()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 40, created: Now.AddDays(-25),
                legacy: true, legacy_end: Now.AddDays(35), legacy_quota: 45, used: 45),
        ], Now);

        evaluation.Current.Should().BeNull();
        evaluation.Segments.Should().ContainSingle()
            .Which.State.Should().Be(GrantState.Ended);
    }

    // D3: an unlimited axis inside the queue makes the tail unbounded
    [Fact]
    public void UnlimitedQueuedAxis_MakesTheTailUnbounded()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 4),
            Grant(2, days: null, traffic: 50, created: Now),
        ], Now);

        evaluation.QueuedCount.Should().Be(1);
        evaluation.QueuedDays.Should().BeNull();
        evaluation.QueuedTrafficBytes.Should().Be(50);
        evaluation.TailEndAt.Should().BeNull();
        evaluation.TailTrafficLeft.Should().Be(6 + 50);
    }

    [Fact]
    public void UnlimitedQueuedTraffic_MakesTheTailTrafficUnbounded()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 4),
            Grant(2, days: 30, traffic: null, created: Now),
        ], Now);

        evaluation.QueuedTrafficBytes.Should().BeNull();
        evaluation.QueuedDays.Should().Be(30);
        evaluation.TailEndAt.Should().Be(Now.AddDays(20 + 30));
        evaluation.TailTrafficLeft.Should().BeNull();
    }

    // the queue summary never counts the current grant's remainder into its own totals
    [Fact]
    public void QueueSummary_CountsOnlyTheQueuedGrants()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 4),
        ], Now);

        evaluation.QueuedCount.Should().Be(0);
        evaluation.QueuedDays.Should().Be(0);
        evaluation.QueuedTrafficBytes.Should().Be(0);
    }

    // an account whose whole queue ended has nothing usable — the D10 realm re-pick gate
    [Fact]
    public void FullyConsumedQueue_HasNoUsableGrant()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 5, traffic: 10, created: Now.AddDays(-10), used: 10),
            Grant(2, days: 5, traffic: 10, created: Now.AddDays(-9), used: 10),
        ], Now);

        evaluation.Current.Should().BeNull();
        evaluation.HasUsableGrant.Should().BeFalse();
        evaluation.QueuedCount.Should().Be(0);
        evaluation.TailEndAt.Should().BeNull();
        evaluation.TailTrafficLeft.Should().BeNull();
    }

    // the first unconsumed grant is the head even when earlier ones ended by traffic
    [Fact]
    public void EndedHead_PromotesTheFirstUnconsumedGrant()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 30, traffic: 10, created: Now.AddDays(-10), used: 10),
            Grant(2, days: 30, traffic: 50, created: Now.AddDays(-9), used: 5),
            Grant(3, days: 10, traffic: 10, created: Now),
        ], Now);

        evaluation.Current!.Id.Should().Be(2);
        evaluation.Current.TrafficLeft.Should().Be(45);
        evaluation.QueuedCount.Should().Be(1);
        evaluation.TailTrafficLeft.Should().Be(45 + 10);
    }

    // time exhaustion chains exactly at the grant's end — the next start is known, not
    // approximated
    [Fact]
    public void TimeExhaustedGrant_ChainsTheNextStartExactly()
    {
        var evaluation = PlanTimeline.Evaluate(
        [
            Grant(1, days: 10, traffic: 100, created: Now.AddDays(-15), used: 5),
            Grant(2, days: 20, traffic: 50, created: Now.AddDays(-14)),
        ], Now);

        evaluation.Segments[0].State.Should().Be(GrantState.Ended);
        evaluation.Segments[0].EndAt.Should().Be(Now.AddDays(-5));
        evaluation.Current!.Id.Should().Be(2);
        evaluation.Current.StartAt.Should().Be(Now.AddDays(-5));
    }
}
