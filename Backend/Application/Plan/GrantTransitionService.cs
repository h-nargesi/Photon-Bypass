using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Plan.Timeline;
using Serilog;

namespace PhotonBypass.Application.Plan;

class GrantTransitionService(
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IPlanUsageReader> usage_reader,
    Lazy<IGrantNoticeService> notice_srv,
    Lazy<IGrantPushService> push_srv) : IGrantTransitionService
{
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IPlanUsageReader> UsageReader { get; } = usage_reader;
    private Lazy<IGrantNoticeService> NoticeSrv { get; } = notice_srv;
    private Lazy<IGrantPushService> PushSrv { get; } = push_srv;

    public Task Run() => Run(null);

    public async Task Run(IReadOnlyCollection<int>? only_accounts)
    {
        var now = DateTime.Now;

        // only accounts with a live sequential grant can transition; the legacy
        // cohort (NULL state) is never rewritten
        var account_ids = await RenewalRepo.Value.GetLiveGrantAccountIds();

        if (only_accounts != null)
        {
            account_ids = [.. account_ids.Where(only_accounts.Contains)];
        }

        if (account_ids.Count == 0) return;

        // batched like the entitlement materializer — three queries for the whole
        // working set, never two per account
        var rows_by_account = (await RenewalRepo.Value.GetByAccountIds(account_ids))
            .GroupBy(row => row.VpnAccountId)
            .ToDictionary(group => group.Key, group => group.OrderBy(row => row.Id).ToList());

        var usages = await UsageReader.Value.GetUsage(account_ids);

        var stamps = new List<GrantStamp>();
        var started = new List<RenewalEntity>();

        foreach (var account_id in account_ids)
        {
            var rows = rows_by_account.GetValueOrDefault(account_id) ?? [];
            var evaluation = PlanTimeline.Evaluate(AccountEntitlementService.MapFacts(rows, usages.GetValueOrDefault(account_id)), now);

            var live = rows
                .Where(row => row.State is RenewalState.Queued or RenewalState.Active)
                .ToDictionary(row => row.Id);

            foreach (var segment in evaluation.Segments)
            {
                if (!live.TryGetValue(segment.Id, out var row)) continue;

                switch (segment.State)
                {
                    // D8: the grant reached the head — the start the engine observed is kept
                    case GrantState.Active or GrantState.PendingActivation when row.State == RenewalState.Queued:
                        stamps.Add(new GrantStamp(row.Id, RenewalState.Queued, RenewalState.Active, segment.StartAt,
                            DeadlineOf(row, segment.StartAt), UsageOffsetOf(rows, row, usages.GetValueOrDefault(account_id))));

                        // D13: «پلن بعدی شما شروع شد». A first-auth grant that is still
                        // waiting has not started — its notice belongs to its activation.
                        if (segment.State == GrantState.Active)
                        {
                            started.Add(row);
                        }

                        break;

                    // D2: the first exhausted axis ended the grant — or D8: its activation
                    // deadline passed unused. A grant that started and ended between two
                    // runs is stamped consumed in one step, with the start the engine saw.
                    case GrantState.Ended when row.State != RenewalState.Consumed:
                        stamps.Add(new GrantStamp(row.Id, row.State!.Value, RenewalState.Consumed, segment.StartAt, null));
                        break;

                    case GrantState.Expired when row.State != RenewalState.Expired:
                        stamps.Add(new GrantStamp(row.Id, row.State!.Value, RenewalState.Expired, segment.StartAt, null));
                        break;
                }
            }
        }

        if (stamps.Count > 0)
        {
            // the rows are stamped first: the notice is attempted once, for the grants THIS run
            // actually moved (the conditional stamp returns their ids) — a failed send is logged,
            // never retried into a duplicate
            var changed = (await RenewalRepo.Value.StampGrants(stamps)).ToHashSet();

            Log.Information("GrantTransitionService stamped {0} grant(s): [{1}]", changed.Count,
                string.Join(", ", stamps.Where(stamp => changed.Contains(stamp.RenewalId)).Select(stamp => $"{stamp.RenewalId}->{stamp.State}")));

            var notified = started.Where(row => changed.Contains(row.Id)).ToList();

            if (notified.Count > 0)
            {
                await NoticeSrv.Value.NotifyStartedAsync(notified);
            }
        }

        // Docs/50 D8: the grants that reached the head are pushed now and the ended ones
        // retired — every run, so a push or retirement that failed earlier is retried
        await PushSrv.Value.PushEligibleAccounts(account_ids);
    }

    /// <summary>
    /// The usage offset of a grant that reaches the head (Docs/50 phase 7, 2026-12-26): the
    /// previous grant's offset plus its quota, capped at the account's current total, so a
    /// forfeited remainder (D2) and an overshoot never reach the next grant. After a legacy
    /// head, or when the total is unknown, the current total itself.
    /// </summary>
    private static long? UsageOffsetOf(List<RenewalEntity> rows, RenewalEntity promoted, PlanUsageSnapshot? usage)
    {
        if (usage == null) return null;

        var previous = rows.LastOrDefault(row => row.Id < promoted.Id && row.State is RenewalState.Consumed or RenewalState.Expired);

        if (previous is not { State: RenewalState.Consumed, UsageAtStart: { } offset, TrafficLimit: { } quota })
        {
            return usage.TrafficUsed;
        }

        return Math.Min(offset + quota, usage.TrafficUsed);
    }

    /// <summary>
    /// D8: a first-auth grant's activation deadline counts from the moment it actually reaches
    /// the head. At purchase the settlement could only count it from the previous grant's
    /// predicted end; a grant promoted early (the previous one ended by traffic) gets its
    /// deadline moved back to the real one. Null for an ordinary grant, an already activated
    /// one, or one settled before the deadline days were stored (none was ever queued).
    /// </summary>
    private static DateTime? DeadlineOf(RenewalEntity row, DateTime? start)
    {
        return row.FirstAuth && row.ActivationDate is null && row.ActivationDeadlineDays is { } days && start is { } observed
            ? observed.AddDays(days)
            : null;
    }
}
