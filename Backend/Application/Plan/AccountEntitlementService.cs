using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Timeline;
using Serilog;

namespace PhotonBypass.Application.Plan;

class AccountEntitlementService(
    Lazy<IVpnAccountRepository> account_repo,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IPlanUsageReader> usage_reader,
    Lazy<IAccountEntitlementRepository> entitlement_repo) : IAccountEntitlementService
{
    private Lazy<IVpnAccountRepository> AccountRepo { get; } = account_repo;
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IPlanUsageReader> UsageReader { get; } = usage_reader;
    private Lazy<IAccountEntitlementRepository> EntitlementRepo { get; } = entitlement_repo;

    public async Task Run()
    {
        var now = DateTime.Now;

        var accounts = await AccountRepo.Value.GetAll();

        if (accounts.Count == 0) return;

        var account_ids = accounts.Select(account => account.Id).ToList();

        // the latest renewal per account only: the legacy cohort interpretation
        // (Docs/50 D11) — the head carries the stacked merged columns, earlier
        // renewals are consumed. O(1) rows per account (the window function).
        var heads = await RenewalRepo.Value.GetLatestByAccountIds(account_ids);

        var usages = await UsageReader.Value.GetUsage(account_ids);

        var existing = (await EntitlementRepo.Value.GetAll()).ToDictionary(row => row.Id);

        var written = 0;
        var divergences = 0;
        var explained = 0;

        foreach (var account in accounts)
        {
            var head = heads.GetValueOrDefault(account.Id);
            var usage = usages.GetValueOrDefault(account.Id);

            var evaluation = head is null
                ? PlanTimeline.Evaluate([], now)
                : PlanTimeline.Evaluate([FactsOf(head, usage)], now);

            var snapshot = SnapshotOf(evaluation, head);

            if (usage is { } expected)
            {
                if (evaluation.Current is null)
                {
                    // the engine says the grant has ended while the decision source
                    // still reports numbers — the known merged-policy residue
                    // (today's readers derive exhaustion downstream); expected
                    explained++;
                }
                else if (snapshot.EffectiveExpiry != expected.ExpirationDate ||
                         snapshot.EffectiveTrafficLeft != expected.TrafficLeft)
                {
                    // the shadow contract (Docs/50 §7 phase 4): for an unconsumed
                    // head the engine's answer must equal the decision source —
                    // anything else is a mapping bug
                    divergences++;
                    Log.Warning(
                        "AccountEntitlement shadow divergence (Docs/50 phase 4): account={AccountId} " +
                        "engine(expiry={EngineExpiry}, traffic-left={EngineTrafficLeft}) " +
                        "decision-source(expiry={SourceExpiry}, traffic-left={SourceTrafficLeft})",
                        account.Id, snapshot.EffectiveExpiry, snapshot.EffectiveTrafficLeft,
                        expected.ExpirationDate, expected.TrafficLeft);
                }
            }

            if (BuildRow(account.Id, snapshot, existing.GetValueOrDefault(account.Id)) is { } row)
            {
                await EntitlementRepo.Value.Save(row);
                written++;
            }
        }

        Log.Information(
            "AccountEntitlement shadow pass (Docs/50 phase 4): {Accounts} accounts, {Written} rows written, " +
            "{Divergences} divergences, {Explained} ended grants the source still reports",
            accounts.Count, written, divergences, explained);
    }

    /// <summary>
    /// The legacy cohort head mapping (Docs/50 D11): the latest renewal with its stacked
    /// merged limits — the allowance is reconstructed from the decision source
    /// (remaining + used), so the engine's answer tracks the per-plane reader exactly.
    /// </summary>
    private static PlanGrantFacts FactsOf(RenewalEntity head, PlanUsageSnapshot? usage)
    {
        var pending = head.FirstAuth && head.ActivationDate is null;

        return new PlanGrantFacts
        {
            Id = head.Id,
            Created = head.Created,
            Days = head.TimeLimitInDays,
            TrafficBytes = head.TrafficLimit,
            FirstAuth = head.FirstAuth,
            ActivationDate = head.ActivationDate,
            // Docs/39 D1: while pending, the row's ExpirationDate holds the deadline
            DeadlineAt = pending ? usage?.ExpirationDate : null,
            Used = usage?.TrafficUsed ?? 0,
            LegacyStacked = true,
            LegacyEndAt = pending ? null : usage?.ExpirationDate,
            LegacyQuota = usage is { TrafficLeft: { } left } ? left + usage.TrafficUsed : null,
        };
    }

    private sealed record EntitlementSnapshot(
        int? CurrentGrantId,
        DateTime? EffectiveExpiry,
        long? EffectiveTrafficLeft,
        byte? Connections,
        int? Bandwidth,
        int QueuedCount,
        int? QueuedDays,
        long? QueuedTrafficBytes,
        DateTime? TailEndAt,
        long? TailTrafficLeft);

    private static EntitlementSnapshot SnapshotOf(TimelineEvaluation evaluation, RenewalEntity? head)
    {
        var current = evaluation.Current;

        return new EntitlementSnapshot(
            CurrentGrantId: current?.Id,
            EffectiveExpiry: current?.EndAt,
            EffectiveTrafficLeft: current?.TrafficLeft,
            Connections: current is null ? null : head?.SimultaneousUser,
            Bandwidth: current is null ? null : head?.RateLimitInMeg,
            QueuedCount: evaluation.QueuedCount,
            QueuedDays: evaluation.QueuedDays,
            QueuedTrafficBytes: evaluation.QueuedTrafficBytes,
            TailEndAt: evaluation.TailEndAt,
            TailTrafficLeft: evaluation.TailTrafficLeft);
    }

    /// <summary>Returns the row to save when something changed; null when the materialized row already carries it.</summary>
    private static AccountEntitlementEntity? BuildRow(
        int account_id, EntitlementSnapshot snapshot, AccountEntitlementEntity? existing)
    {
        if (existing is { } row &&
            row.CurrentGrantId == snapshot.CurrentGrantId &&
            row.EffectiveExpiry == snapshot.EffectiveExpiry &&
            row.EffectiveTrafficLeft == snapshot.EffectiveTrafficLeft &&
            row.Connections == snapshot.Connections &&
            row.Bandwidth == snapshot.Bandwidth &&
            row.QueuedCount == snapshot.QueuedCount &&
            row.QueuedDays == snapshot.QueuedDays &&
            row.QueuedTrafficBytes == snapshot.QueuedTrafficBytes &&
            row.TailEndAt == snapshot.TailEndAt &&
            row.TailTrafficLeft == snapshot.TailTrafficLeft)
        {
            return null;
        }

        if (existing is null)
        {
            return new AccountEntitlementEntity
            {
                Id = account_id,
                CurrentGrantId = snapshot.CurrentGrantId,
                EffectiveExpiry = snapshot.EffectiveExpiry,
                EffectiveTrafficLeft = snapshot.EffectiveTrafficLeft,
                Connections = snapshot.Connections,
                Bandwidth = snapshot.Bandwidth,
                QueuedCount = snapshot.QueuedCount,
                QueuedDays = snapshot.QueuedDays,
                QueuedTrafficBytes = snapshot.QueuedTrafficBytes,
                TailEndAt = snapshot.TailEndAt,
                TailTrafficLeft = snapshot.TailTrafficLeft,
                Version = 1,
                UpdatedAt = DateTime.Now,
            };
        }

        existing.CurrentGrantId = snapshot.CurrentGrantId;
        existing.EffectiveExpiry = snapshot.EffectiveExpiry;
        existing.EffectiveTrafficLeft = snapshot.EffectiveTrafficLeft;
        existing.Connections = snapshot.Connections;
        existing.Bandwidth = snapshot.Bandwidth;
        existing.QueuedCount = snapshot.QueuedCount;
        existing.QueuedDays = snapshot.QueuedDays;
        existing.QueuedTrafficBytes = snapshot.QueuedTrafficBytes;
        existing.TailEndAt = snapshot.TailEndAt;
        existing.TailTrafficLeft = snapshot.TailTrafficLeft;
        existing.Version++;
        existing.UpdatedAt = DateTime.Now;

        return existing;
    }
}
