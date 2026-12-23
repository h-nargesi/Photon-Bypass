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

        // the hourly job (like the Docs/46 re-baseline, not a hot path): every
        // row of every account — the queue cap (D9) keeps the sequential tail
        // small, the legacy history is what it is
        var renewals_by_account = (await RenewalRepo.Value.GetByAccountIds(account_ids))
            .GroupBy(row => row.VpnAccountId)
            .ToDictionary(group => group.Key, group => group.OrderBy(row => row.Id).ToList());

        var usages = await UsageReader.Value.GetUsage(account_ids);

        var existing = (await EntitlementRepo.Value.GetAll()).ToDictionary(row => row.Id);

        var written = 0;
        var divergences = 0;
        var explained = 0;

        foreach (var account in accounts)
        {
            var rows = renewals_by_account.GetValueOrDefault(account.Id) ?? [];
            var usage = usages.GetValueOrDefault(account.Id);

            var evaluation = PlanTimeline.Evaluate(MapFacts(rows, usage), now);
            var snapshot = SnapshotOf(evaluation, HeadRowOf(rows));

            if (usage is { } expected && evaluation.Current is { } current)
            {
                // the shadow contract (Docs/50 phase 4/5): the engine's TAIL — the
                // merged-lookahead answer the projection pushes — must equal the
                // decision source; anything else is a mapping bug
                if (evaluation.TailEndAt != expected.ExpirationDate ||
                    evaluation.TailTrafficLeft != expected.TrafficLeft)
                {
                    divergences++;
                    Log.Warning(
                        "AccountEntitlement shadow divergence (Docs/50 phase 5): account={AccountId} " +
                        "engine-tail(expiry={TailEnd}, traffic-left={TailTrafficLeft}) " +
                        "decision-source(expiry={SourceExpiry}, traffic-left={SourceTrafficLeft})",
                        account.Id, evaluation.TailEndAt, evaluation.TailTrafficLeft,
                        expected.ExpirationDate, expected.TrafficLeft);
                }
            }
            else if (usage is { } expected_ended && evaluation.Current is null)
            {
                // the engine says the grant has ended while the decision source
                // still reports numbers — the known merged-policy residue;
                // expected, not a bug
                explained++;
            }

            if (BuildRow(account.Id, snapshot, existing.GetValueOrDefault(account.Id)) is { } row)
            {
                await EntitlementRepo.Value.Save(row);
                written++;
            }
        }

        Log.Information(
            "AccountEntitlement pass (Docs/50 phase 5): {Accounts} accounts, {Written} rows written, " +
            "{Divergences} divergences, {Explained} ended grants the source still reports",
            accounts.Count, written, divergences, explained);
    }

    public async Task<TimelineEvaluation> EvaluateAccount(int account_id)
    {
        var rows = await RenewalRepo.Value.GetTimelineByAccount(account_id);
        var usage = await UsageReader.Value.GetUsage(account_id);

        return PlanTimeline.Evaluate(MapFacts(rows, usage), DateTime.Now);
    }

    /// <summary>
    /// The grant facts of one account (Docs/50 D11 + phase 5): the legacy cohort's last
    /// NULL-state row is the head with its stacked merged limits — its quota reconstructed
    /// from the decision source minus the queue's own quotas, since the merged answer (the
    /// x-ui lookahead push, the stacked view) covers the whole queue. Sequential rows (a set
    /// state) carry their own limits; each row's usage is derived from the merged remaining
    /// minus the quotas behind it, which distributes the merged truth across the queue.
    /// </summary>
    internal static List<PlanGrantFacts> MapFacts(List<RenewalEntity> rows, PlanUsageSnapshot? usage)
    {
        // the legacy cohort's stacked head: the last NULL-state row (earlier NULL rows
        // are consumed); after the D11 backfill it is the account's only NULL row — the
        // permanent marker of a migrated grant. A terminal row (consumed, expired,
        // revoked) never re-enters the timeline: only live sequential rows do.
        var legacy_head = rows.LastOrDefault(row => row.State == null);
        var sequential = rows.Where(IsLive).ToList();

        var merged_left = usage?.TrafficLeft;
        var merged_expiry = usage?.ExpirationDate;
        var total_used = usage?.TrafficUsed ?? 0;

        // the quota suffix behind each sequential row (its own position excluded)
        var behind = new long[sequential.Count + 1];

        for (var i = sequential.Count - 1; i >= 0; i--)
        {
            behind[i] = behind[i + 1] + (sequential[i].TrafficLimit ?? 0);
        }

        var facts = new List<PlanGrantFacts>();

        if (legacy_head != null)
        {
            // the whole queue rides on the merged answer: the head's own share is
            // the merged remaining minus the queued grants' quotas (D3)
            var queued_total = behind[0];

            facts.Add(new PlanGrantFacts
            {
                Id = legacy_head.Id,
                Created = legacy_head.Created,
                Days = legacy_head.TimeLimitInDays,
                TrafficBytes = legacy_head.TrafficLimit,
                Connections = legacy_head.SimultaneousUser,
                Bandwidth = legacy_head.RateLimitInMeg,
                FirstAuth = legacy_head.FirstAuth,
                ActivationDate = legacy_head.ActivationDate,
                DeadlineAt = legacy_head.FirstAuth && legacy_head.ActivationDate == null ? merged_expiry : null,
                Used = total_used,
                LegacyStacked = true,
                LegacyEndAt = legacy_head.FirstAuth && legacy_head.ActivationDate == null ? null : merged_expiry,
                LegacyQuota = merged_left is { } left
                    ? Math.Max(0, left - queued_total) + total_used
                    : null,
            });
        }

        for (var i = 0; i < sequential.Count; i++)
        {
            var row = sequential[i];

            // the row's share of the merged remaining: everything behind it stays
            // queued, so the merged value minus that suffix is what this row may
            // still consume — for the head the exact remaining, for a queued row
            // at least its own quota (usage 0)
            var row_left = merged_left is { } left ? Math.Max(0, left - behind[i + 1]) : (long?)null;
            var used = row.TrafficLimit is { } quota && row_left is { } row_left_value
                ? Math.Max(0, quota - row_left_value)
                : 0;

            facts.Add(new PlanGrantFacts
            {
                Id = row.Id,
                Created = row.Created,
                Days = row.TimeLimitInDays,
                TrafficBytes = row.TrafficLimit,
                Connections = row.SimultaneousUser,
                Bandwidth = row.RateLimitInMeg,
                FirstAuth = row.FirstAuth,
                ActivationDate = row.ActivationDate,
                DeadlineAt = row.FirstAuth && row.ActivationDate == null ? row.ExpirationDate : null,
                // Docs/50 D8: a start the transition service observed is the fact — it
                // overrides the prediction, so a grant promoted by a traffic boundary
                // keeps its window instead of sliding with every evaluation
                ObservedStart = row.StartAt,
                Used = used,
            });
        }

        return facts;
    }

    /// <summary>A sequential row that still takes part in the timeline: queued behind the head, or the head.</summary>
    private static bool IsLive(RenewalEntity row)
    {
        return row.State is RenewalState.Queued or RenewalState.Active;
    }

    /// <summary>The head row of the facts (the legacy head, else the first live sequential row).</summary>
    private static RenewalEntity? HeadRowOf(List<RenewalEntity> rows)
    {
        return rows.LastOrDefault(row => row.State == null) ?? rows.FirstOrDefault(IsLive);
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
            Connections: current?.Connections ?? head?.SimultaneousUser,
            Bandwidth: current?.Bandwidth ?? head?.RateLimitInMeg,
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
