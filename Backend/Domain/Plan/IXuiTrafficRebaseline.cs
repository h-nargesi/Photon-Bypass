namespace PhotonBypass.Domain.Plan;

/// <summary>
/// Docs/46 D2: the one-time re-baseline of the x-ui traffic history behind the
/// 2026-12-07 migration cohort. The migration seeded the renewal columns
/// (TrafficUsed / LastSeenCounter / CumulativeTrafficLeft) straight from the
/// old world without writing the TrafficData rows the view's band math sums,
/// so the view's TrafficLeft is inflated or NULL and the renewal stacking
/// re-granted consumed quota. The operation inserts one synthetic legacy row
/// per account carrying the deficit, so the view's cumulative sum matches the
/// renewal columns — and with <paramref name="align"/> also the quota x-ui
/// enforces. It runs behind the realm's traffic token (Docs/43 D5), writes
/// each account inside one transaction and is idempotent (the legacy row's
/// session id).
/// </summary>
public interface IXuiTrafficRebaseline
{
    /// <param name="dry_run">Compute and report only — nothing is written (the default of the admin endpoint).</param>
    /// <param name="align">
    /// Docs/46 D3: also re-pin the latest renewal's CumulativeTrafficLeft to the
    /// quota the x-ui client enforces today — the business decision for the
    /// over-granted migration purchases (accept the grant, align the panel to
    /// the enforcement). Without it only the missing history is written and the
    /// panel's own columns stay untouched.
    /// </param>
    Task<List<XuiTrafficRebaselineRow>> Run(bool dry_run, bool align);
}

/// <summary>One account's re-baseline outcome, for the admin report.</summary>
public sealed record XuiTrafficRebaselineRow
{
    public required int AccountId { get; init; }

    public required string Username { get; init; }

    public required int RealmId { get; init; }

    /// <summary>
    /// <c>legacy-inserted</c>, <c>aligned</c>, <c>aligned+legacy-inserted</c>,
    /// <c>dry-run:…</c> or <c>skipped:…</c> with the reason.
    /// </summary>
    public required string Action { get; init; }

    /// <summary>The bytes the legacy row carries — the history invisible to the view until now.</summary>
    public long DeficitBytes { get; init; }

    /// <summary>The latest renewal's TrafficUsed column (the decision source, Docs/46 D1).</summary>
    public long TrafficUsedBytes { get; init; }

    /// <summary>The TrafficData sum the view sees today, legacy rows excluded.</summary>
    public long TrafficDataSumBytes { get; init; }

    /// <summary>The quota the x-ui client enforces today (0 = unlimited).</summary>
    public long XuiQuotaBytes { get; init; }

    public long? OldCumulativeTrafficLeft { get; init; }

    public long? NewCumulativeTrafficLeft { get; init; }
}
