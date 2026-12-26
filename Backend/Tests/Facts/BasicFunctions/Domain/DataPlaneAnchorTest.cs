using FluentAssertions;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Test.Facts.BasicFunctions.Domain;

/// <summary>
/// Docs/50 phase 6: the data-plane binding owns the x-ui counter anchor, and the renewal's
/// legacy columns are a read-only transitional source for the deploy window of the D11 anchor
/// copy — the previous release keeps polling and pushing until it stops. Every row of the
/// table is one shape of that window; after it, the binding always answers.
/// </summary>
public class DataPlaneAnchorTest
{
    private static readonly DateTime T0 = new(2026, 12, 24, 12, 0, 0);

    private static RenewalEntity Renewal(long? counter, DateTime? poll, DateTime? created = null)
    {
        return new RenewalEntity
        {
            Id = 7,
            VpnAccountId = 3,
            LastSeenCounter = counter,
            LastPollTime = poll,
            Created = created ?? T0.AddDays(-30),
        };
    }

    private static DataPlaneBindingEntity Binding(long? counter, DateTime? poll)
    {
        return new DataPlaneBindingEntity { Id = 1, AccountId = 3, CounterAnchor = counter, LastPollAt = poll };
    }

    [Fact]
    public void TheBindingOwnsTheAnchor()
    {
        // the copy itself: binding and renewal carry the same poll — the binding answers
        DataPlaneAnchor.Of(Binding(500, T0.AddMinutes(-10)), Renewal(500, T0.AddMinutes(-10)))
            .Should().Be((500L, T0.AddMinutes(-10)));
    }

    [Fact]
    public void NoBindingYet_ReadsTheRenewalColumns()
    {
        // a deployment whose batch has not run: the pre-phase columns are all there is
        DataPlaneAnchor.Of(null, Renewal(500, T0.AddMinutes(-5)))
            .Should().Be((500L, T0.AddMinutes(-5)));

        DataPlaneAnchor.Of(null, Renewal(null, null))
            .Should().Be((null, (DateTime?)null));
    }

    [Fact]
    public void RenewalPolledAfterTheCopy_IsTheFresherTruth()
    {
        // the previous release polled the renewal after the copy: its 600 is the real
        // anchor — the stale 500 would charge that delta twice
        DataPlaneAnchor.Of(Binding(500, T0.AddMinutes(-10)), Renewal(600, T0.AddMinutes(-5)))
            .Should().Be((600L, T0.AddMinutes(-5)));
    }

    [Fact]
    public void SeededBindingWithoutAPoll_YieldsToTheFirstRealPoll()
    {
        // a migration-cohort renewal was copied with its seeded counter but no poll time;
        // the previous release then polled — that poll is the truth
        DataPlaneAnchor.Of(Binding(5000, null), Renewal(5100, T0.AddMinutes(-5)))
            .Should().Be((5100L, T0.AddMinutes(-5)));
    }

    [Fact]
    public void PurchaseAfterTheLastPoll_ItsPushResetTheCounter()
    {
        // the previous release settled a purchase after the binding's last poll: its push
        // reset the x-ui counter, so the old anchor is void — the first poll charges
        // everything since the reset instead of missing the old anchor's share
        DataPlaneAnchor.Of(Binding(500, T0.AddMinutes(-10)), Renewal(null, null, T0.AddMinutes(-3)))
            .Should().Be((null, (DateTime?)null));
    }

    [Fact]
    public void ThisReleasePushReset_NothingIsFresher()
    {
        // an anchor-less, never-polled binding is this release's own push reset — stale
        // renewal columns (a legacy row that kept them) must not revive the old epoch
        DataPlaneAnchor.Of(Binding(null, null), Renewal(500, T0.AddMinutes(-5)))
            .Should().Be((null, (DateTime?)null));
    }

    [Fact]
    public void GrantQueuedBeforeTheLastPoll_KeepsTheBindingAnchor()
    {
        // a grant queued by this release before the last poll: the push re-based the
        // binding then, and the poll after it stamped the anchor — the binding answers
        DataPlaneAnchor.Of(Binding(700, T0.AddMinutes(-2)), Renewal(null, null, T0.AddMinutes(-3)))
            .Should().Be((700L, T0.AddMinutes(-2)));
    }
}
