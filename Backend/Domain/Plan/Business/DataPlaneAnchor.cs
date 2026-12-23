using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Domain.Plan.Business;

/// <summary>
/// Which counter anchor governs a poll of one account (Docs/50 phase 6). The data-plane
/// binding owns the anchor; the renewal's columns are a read-only transitional source for the
/// deploy window of the D11 anchor copy, because the previous release keeps writing them until
/// it stops:
/// <list type="bullet">
/// <item>a renewal it polled AFTER the copy is the fresher truth — a stale copy would charge
/// that delta twice, or miss it;</item>
/// <item>a purchase it settled after the binding's last poll reset the x-ui counter, so that
/// anchor is void and the first poll charges everything since the reset.</item>
/// </list>
/// Once this release owns the account (every push re-bases the binding, every poll stamps it)
/// the binding always answers: an anchor-less, never-polled binding is this release's own push
/// reset, and nothing is fresher than it. This is the only place that may consult the two
/// legacy <see cref="RenewalEntity"/> anchor columns.
/// </summary>
public static class DataPlaneAnchor
{
    public static (long? CounterAnchor, DateTime? LastPoll) Of(DataPlaneBindingEntity? binding, RenewalEntity renewal)
    {
        var binding_is_reset = binding is { LastPollAt: null, CounterAnchor: null };

        if (!binding_is_reset &&
            renewal.LastPollTime is { } renewal_poll &&
            (binding?.LastPollAt is not { } binding_poll || renewal_poll > binding_poll))
        {
            return (renewal.LastSeenCounter, renewal_poll);
        }

        if (binding is null)
        {
            return (renewal.LastSeenCounter, renewal.LastPollTime);
        }

        // a purchase newer than the binding's last poll: its push reset the counter after
        // that poll, and the release that settled it did not re-base the binding
        if (binding.LastPollAt is { } poll && renewal.Created > poll)
        {
            return (null, null);
        }

        return (binding.CounterAnchor, binding.LastPollAt);
    }
}
