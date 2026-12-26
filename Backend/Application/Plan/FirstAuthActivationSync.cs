using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using Serilog;

namespace PhotonBypass.Application.Plan;

/// <summary>
/// The hourly first-auth activation sync (Docs/39 D7): the second writer of
/// <c>Renewal.ExpirationDate</c>. Two sources, in order of authority:
/// <list type="number">
/// <item>the router's <c>user-profile.end-time</c> — on RouterOS versions where
/// a first-auth profile starts on first use, the router-computed expiry is
/// exact and the user-profile assignment is tied to this renewal;</item>
/// <item>the earliest recorded <c>TrafficData.StartSession</c> at or after the
/// renewal was created — the fallback for versions where the profile never
/// leaves <c>waiting</c> (probed on the 7.20.6 test VM — Docs/39 §probe).</item>
/// </list>
/// Either way the stamp happens once — <c>ActivationDate IS NULL</c> is the
/// idempotency guard. A parseable but stale router end-time is ignored when its
/// implied activation predates the renewal.
/// </summary>
public interface IFirstAuthActivationSync
{
    Task Run();
}

class FirstAuthActivationSync(
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<ISessionRadiusSyncService> session_radius_srv) : IFirstAuthActivationSync
{
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;

    private Lazy<ISessionRadiusSyncService> SessionRadiusSrv { get; } = session_radius_srv;

    /// <summary>The one stamp of an observed activation: its expiry, start, and authoritative source.</summary>
    private sealed record ActivationStamps(DateTime Expiry, DateTime Activation, string Source);

    public async Task Run()
    {
        var pending = await RenewalRepo.Value.GetPendingFirstAuth();

        if (pending.Count == 0) return;

        var matched = new List<(PendingFirstAuthRow Row, ActivationStamps Stamps)>();
        var still_pending = new List<PendingFirstAuthRow>();

        foreach (var realm_group in pending.GroupBy(row => row.RealmId))
        {
            var observed = await SessionRadiusSrv.Value.GetFirstAuthEndTimes(
                realm_group.Key, realm_group.Select(ToQuery));

            var observed_end_times = observed
                .GroupBy(binding => binding.RenewalId)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(binding => binding.EndTime).First().EndTime);

            foreach (var row in realm_group)
            {
                var stamps = observed_end_times.TryGetValue(row.RenewalId, out var end_time)
                    ? FromRouter(row, end_time)
                    : null;

                if (stamps != null)
                {
                    matched.Add((row, stamps));
                }
                else
                {
                    still_pending.Add(row);
                }
            }
        }

        if (still_pending.Count > 0)
        {
            // RouterOS 7.20.6 keeps first-auth profiles waiting after successful
            // authentication. Use the first persisted session, not the view's
            // LastConnectTime (which is the latest positive-traffic session).
            var first_sessions = await RenewalRepo.Value.GetFirstTrafficSessionStarts(
                still_pending.Select(row => row.RenewalId));

            foreach (var row in still_pending)
            {
                if (row.Days is not short days ||
                    !first_sessions.TryGetValue(row.RenewalId, out var activation))
                {
                    continue;
                }

                matched.Add((row, new ActivationStamps(activation.AddDays(days), activation, "traffic")));
            }
        }

        await Correct(matched);
    }

    private static ActivationStamps? FromRouter(PendingFirstAuthRow row, DateTime? end_time)
    {
        if (row.Days is not short days) return null;

        if (end_time is not { } expiry) return null;

        var activation = expiry.AddDays(-days);

        if (activation < row.RenewalCreated)
        {
            Log.Warning(
                "FirstAuthActivationSync ignored a router end-time that predates its renewal: renewal-id={0}, end-time={1}, implied-activation={2}, created={3}",
                row.RenewalId, expiry, activation, row.RenewalCreated);
            return null;
        }

        return new ActivationStamps(expiry, activation, "router");
    }

    private async Task Correct(IEnumerable<(PendingFirstAuthRow Row, ActivationStamps Stamps)> matched)
    {
        var matches = matched.ToList();
        if (matches.Count == 0) return;

        // the entities are re-read fresh BY ID (Docs/50 D8: the pending head is not
        // necessarily the account's latest renewal once a grant is queued behind it): the
        // write only lands on a renewal that is still pending, so the correction is
        // idempotent by its guard
        var fresh = (await RenewalRepo.Value.GetByIds(matches.Select(pair => pair.Row.RenewalId)))
            .ToDictionary(renewal => renewal.Id);

        var changed = new List<(RenewalEntity Renewal, string Source)>();

        foreach (var (row, stamps) in matches)
        {
            var renewal = fresh.GetValueOrDefault(row.RenewalId);

            if (renewal is not { FirstAuth: true, ActivationDate: null }) continue;

            // a grant that left the head meanwhile (expired, consumed) is never activated
            if (renewal.State is not (null or RenewalState.Active)) continue;

            if (renewal.TimeLimitInDays is not short days)
            {
                Log.Error("FirstAuthActivationSync: a pending first-auth renewal without days is skipped: " +
                          "(renewal-id={0}, account-id={1})", renewal.Id, row.AccountId);
                continue;
            }

            renewal.ActivationDate = stamps.Activation;
            renewal.ExpirationDate = stamps.Expiry;

            changed.Add((renewal, stamps.Source));
        }

        if (changed.Count == 0) return;

        await RenewalRepo.Value.DbContext.BeginTransactionAsync();

        try
        {
            await RenewalRepo.Value.Save(changed.Select(item => item.Renewal));

            await RenewalRepo.Value.DbContext.CommitAsync();
        }
        catch
        {
            try
            {
                await RenewalRepo.Value.DbContext.RollbackAsync();
            }
            catch (Exception rollback_error)
            {
                Log.Error(rollback_error, "FirstAuthActivationSync rollback failed");
            }

            throw;
        }

        Log.Information("FirstAuthActivationSync corrected {0} first-auth activation(s): [{1}]",
            changed.Count, string.Join(", ", changed.Select(item =>
                $"{item.Renewal.Id}[{item.Source}]@{item.Renewal.ActivationDate:yyyy-MM-dd HH:mm}->{item.Renewal.ExpirationDate:yyyy-MM-dd HH:mm}")));
    }

    private static FirstAuthQuery ToQuery(PendingFirstAuthRow row) => new()
    {
        RenewalId = row.RenewalId,
        Username = row.Username,
        Days = row.Days,
        TrafficBytes = row.TrafficBytes,
        Rate = row.Rate,
        Burst = row.Burst,
        Connections = row.Connections,
    };
}
