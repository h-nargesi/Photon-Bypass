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
/// exact;</item>
/// <item>the panel's own session data (the PlanState <c>LastConnectTime</c>) —
/// the fallback for versions where the profile never leaves <c>waiting</c>
/// (probed on the 7.20.6 test VM: the profile authenticates and grants the
/// session, but <c>end-time</c> answers <c>not-yet-running</c> through the whole
/// session lifecycle — Docs/39 §probe).</item>
/// </list>
/// Either way the stamp happens once — <c>ActivationDate IS NULL</c> is the
/// idempotency guard — and <c>ActivationDate + TimeLimitInDays</c> becomes the
/// real expiry.
/// </summary>
public interface IFirstAuthActivationSync
{
    Task Run();
}

class FirstAuthActivationSync(
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<ISessionRadiusSyncService> session_radius_srv,
    Lazy<IPlanStateRepository> plan_state_repo) : IFirstAuthActivationSync
{
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;

    private Lazy<ISessionRadiusSyncService> SessionRadiusSrv { get; } = session_radius_srv;

    private Lazy<IPlanStateRepository> PlanStateRepo { get; } = plan_state_repo;

    /// <summary>The one stamp of an observed activation: the real expiry and the moment the plan started.</summary>
    private sealed record ActivationStamps(DateTime Expiry, DateTime Activation);

    public async Task Run()
    {
        var pending = await RenewalRepo.Value.GetPendingFirstAuth();

        if (pending.Count == 0) return;

        // source 1: the router's end-time, where the version starts the profile
        var still_pending = new List<PendingFirstAuthRow>();

        foreach (var realm_group in pending.GroupBy(row => row.RealmId))
        {
            var observed = await SessionRadiusSrv.Value.GetFirstAuthEndTimes(
                realm_group.Key, realm_group.Select(ToQuery));

            var observed_end_times = observed.ToDictionary(binding => binding.Username, binding => binding.EndTime);

            await Correct(realm_group, row => Task.FromResult(FromRouter(row, observed_end_times)));

            still_pending.AddRange(realm_group.Where(row => !observed_end_times.ContainsKey(row.Username)));
        }

        if (still_pending.Count == 0) return;

        // source 2 (Docs/39 D7-fallback): the account connected — the PlanState
        // LastConnectTime says so — while the router never started the profile
        await Correct(still_pending, FromPanel);
    }

    private static ActivationStamps? FromRouter(PendingFirstAuthRow row, Dictionary<string, DateTime> observed)
    {
        if (row.Days is not short days) return null;

        if (!observed.TryGetValue(row.Username, out var end_time)) return null;

        // the router computed the expiry: the activation is its start
        return new ActivationStamps(end_time, end_time.AddDays(-days));
    }

    private async Task<ActivationStamps?> FromPanel(PendingFirstAuthRow row)
    {
        if (row.Days is not short days) return null;

        var state = await PlanStateRepo.Value.GetPlanState(row.AccountId);

        if (state?.LastConnectTime is not { } connect_time) return null;

        // a revived account carries old sessions: only a connection after the
        // purchase is the activation (Docs/31 D3 revival)
        if (connect_time < row.RenewalCreated) return null;

        return new ActivationStamps(connect_time.AddDays(days), connect_time);
    }

    private async Task Correct(IEnumerable<PendingFirstAuthRow> pending, Func<PendingFirstAuthRow, Task<ActivationStamps?>> resolve)
    {
        var matched = new List<(PendingFirstAuthRow Row, ActivationStamps Stamps)>();

        foreach (var row in pending)
        {
            var stamps = await resolve(row);

            if (stamps != null) matched.Add((row, stamps));
        }

        if (matched.Count == 0) return;

        // the entities are re-read fresh: the write only lands on a renewal that
        // is still pending, so the correction is idempotent by its guard
        var latest = await RenewalRepo.Value.GetLatestByAccountIds(matched.Select(pair => pair.Row.AccountId));

        var changed = new List<RenewalEntity>();

        foreach (var (row, stamps) in matched)
        {
            var renewal = latest.GetValueOrDefault(row.AccountId);

            if (renewal is not { FirstAuth: true, ActivationDate: null }) continue;

            if (renewal.TimeLimitInDays is not short days)
            {
                Log.Error("FirstAuthActivationSync: a pending first-auth renewal without days is skipped: " +
                          "(renewal-id={0}, account-id={1})", renewal.Id, row.AccountId);
                continue;
            }

            renewal.ActivationDate = stamps.Activation;
            renewal.ExpirationDate = stamps.Expiry;

            changed.Add(renewal);
        }

        if (changed.Count == 0) return;

        await RenewalRepo.Value.DbContext.BeginTransactionAsync();

        try
        {
            await RenewalRepo.Value.Save(changed);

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
            changed.Count, string.Join(", ", changed.Select(renewal => $"{renewal.Id}@{renewal.ActivationDate:yyyy-MM-dd HH:mm}")));
    }

    private static FirstAuthQuery ToQuery(PendingFirstAuthRow row) => new()
    {
        Username = row.Username,
        Days = row.Days,
        TrafficBytes = row.TrafficBytes,
        Rate = row.Rate,
        Burst = row.Burst,
    };
}
