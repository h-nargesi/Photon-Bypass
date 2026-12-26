using FluentAssertions;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Test.Facts.BasicFunctions.Business;

public class PlanStateBusinessTest
{
    [Theory]
    // Finishing = strictly less than 10% of time or traffic left (P5/M8)
    [InlineData(99, 1000, true)]      // traffic 9.9% left → finishing
    [InlineData(100, 1000, false)]    // traffic exactly 10% left → not finishing
    [InlineData(101, 1000, false)]    // traffic 10.1% left → not finishing
    public void IsFinishing_TrafficBoundary(double traffic_left, long traffic_limit, bool expected)
    {
        var entity = new PlanStateEntity
        {
            TrafficLeft = (long)traffic_left,
            TrafficLimit = traffic_limit,
        };

        entity.IsFinishing().Should().Be(expected);
    }

    [Theory]
    [InlineData(99, true)]    // time 9.9% left → finishing
    [InlineData(101, false)]  // time 10.1% left → not finishing
    public void IsFinishing_TimeBoundary(double days_left, bool expected)
    {
        var entity = new PlanStateEntity
        {
            ExpirationDate = DateTime.Now.AddDays(days_left),
            TimeLimitInDays = 1000,
        };

        entity.IsFinishing().Should().Be(expected);
    }

    [Fact]
    public void IsFinishing_WhenEitherSideIsFinishing()
    {
        // traffic under threshold alone
        new PlanStateEntity
        {
            ExpirationDate = DateTime.Now.AddDays(500),
            TimeLimitInDays = 1000,
            TrafficLeft = 1,
            TrafficLimit = 1000,
        }.IsFinishing().Should().BeTrue();

        // time under threshold alone
        new PlanStateEntity
        {
            ExpirationDate = DateTime.Now.AddDays(1),
            TimeLimitInDays = 1000,
            TrafficLeft = 900,
            TrafficLimit = 1000,
        }.IsFinishing().Should().BeTrue();

        // both comfortably above threshold
        new PlanStateEntity
        {
            ExpirationDate = DateTime.Now.AddDays(300),
            TimeLimitInDays = 1000,
            TrafficLeft = 300,
            TrafficLimit = 1000,
        }.IsFinishing().Should().BeFalse();
    }

    // Docs/39 D8: a pending first-auth plan keeps its time axis out of the
    // exhaustion derivation — the stored date is the activation deadline,
    // not a consumption window
    [Fact]
    public void IsExhausted_PendingFirstAuth_IgnoresTheDeadline()
    {
        // deadline long past, activation still pending → not exhausted
        PlanStateBusiness.IsExhausted(true, DateTime.Now.AddDays(-1), 10_000_000, activation_pending: true)
            .Should().BeFalse();

        // the same row without the flag → exhausted
        PlanStateBusiness.IsExhausted(true, DateTime.Now.AddDays(-1), 10_000_000, activation_pending: false)
            .Should().BeTrue();

        // the traffic axis still decides on its own
        PlanStateBusiness.IsExhausted(true, DateTime.Now.AddDays(30), 0, activation_pending: true)
            .Should().BeTrue();
    }

    [Theory]
    // Docs/39 D8: pending = a plan, first-auth, and no stamped activation
    [InlineData(true, true, null, true)]
    [InlineData(true, true, "2026-12-01", false)]
    [InlineData(true, false, null, false)]
    [InlineData(false, true, null, false)]
    public void IsActivationPending_DerivesFromThePlanRow(bool has_plan, bool first_auth, string? activation_date, bool expected)
    {
        var activation = activation_date is null ? (DateTime?)null : DateTime.Parse(activation_date);

        PlanStateBusiness.IsActivationPending(has_plan, first_auth, activation).Should().Be(expected);
    }

    [Fact]
    public void GetRemainsTitle_PendingFirstAuth_SaysWhatStartsIt()
    {
        var entity = new PlanStateEntity
        {
            // Docs/39 D1: ExpirationDate holds the activation deadline while pending
            FirstAuth = true,
            ActivationDate = null,
            ExpirationDate = DateTime.Now.AddDays(14),
        };

        var title = entity.GetRemainsTitle();

        title.Should().NotBeNull();
        title.Should().StartWith("شروع با اولین اتصال");
        title.Should().Contain("مهلت");
    }

    // Docs/50 §5.1: the merged policy stacks the remaining numerators while
    // the denominators stay the latest renewal's own limits — both percents
    // clamp into 0..100 so the dashboard bars and IsFinishing keep reading
    // sane values until the sequential model replaces the formula
    [Theory]
    [InlineData(2_000, 1_000, 100)]   // stacked remaining, twice the own limit
    [InlineData(1_000, 1_000, 100)]   // exactly full
    [InlineData(500, 1_000, 50)]      // a plain value passes through
    [InlineData(-5, 1_000, 0)]        // consumed past the quota
    [InlineData(0, 1_000, 0)]         // exhausted
    public void TrafficLeftPercent_ClampsIntoTheBarRange(long traffic_left, long traffic_limit, double expected)
    {
        var entity = new PlanStateEntity
        {
            TrafficLeft = traffic_left,
            TrafficLimit = traffic_limit,
        };

        entity.TrafficLeftPercent.Should().Be(expected);
    }

    [Theory]
    [InlineData(250, 100, 100)]   // stacked time, 2.5x the own limit
    [InlineData(50, 100, 50)]     // a plain value passes through
    [InlineData(-2, 100, 0)]      // already expired
    public void TimeLeftPercent_ClampsIntoTheBarRange(double days_left, short time_limit_in_days, double expected)
    {
        var entity = new PlanStateEntity
        {
            ExpirationDate = DateTime.Now.AddDays(days_left),
            TimeLimitInDays = time_limit_in_days,
        };

        entity.TimeLeftPercent.Should().BeApproximately(expected, 0.01);
    }

    [Fact]
    public void Percent_UnlimitedAxis_StaysNull()
    {
        var entity = new PlanStateEntity
        {
            TrafficLeft = 1_000,
            TrafficLimit = null,
            ExpirationDate = DateTime.Now.AddDays(10),
            TimeLimitInDays = null,
        };

        entity.TrafficLeftPercent.Should().BeNull();
        entity.TimeLeftPercent.Should().BeNull();
    }
}
