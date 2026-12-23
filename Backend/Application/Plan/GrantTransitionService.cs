using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Plan.Timeline;
using Serilog;

namespace PhotonBypass.Application.Plan;

class GrantTransitionService(
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IPlanUsageReader> usage_reader,
    Lazy<IGrantNoticeService> notice_srv) : IGrantTransitionService
{
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IPlanUsageReader> UsageReader { get; } = usage_reader;
    private Lazy<IGrantNoticeService> NoticeSrv { get; } = notice_srv;

    public async Task Run()
    {
        var now = DateTime.Now;

        // only accounts with a live sequential grant can transition; the legacy
        // cohort (NULL state) is never rewritten
        var account_ids = await RenewalRepo.Value.GetLiveGrantAccountIds();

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
                        stamps.Add(new GrantStamp(row.Id, RenewalState.Active, segment.StartAt, DeadlineOf(row, segment.StartAt)));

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
                        stamps.Add(new GrantStamp(row.Id, RenewalState.Consumed, segment.StartAt, null));
                        break;

                    case GrantState.Expired when row.State != RenewalState.Expired:
                        stamps.Add(new GrantStamp(row.Id, RenewalState.Expired, segment.StartAt, null));
                        break;
                }
            }
        }

        if (stamps.Count == 0) return;

        // the rows are stamped first: the notice is attempted once, for the grants this
        // run saw starting — a failed send is logged, never retried into a duplicate
        await RenewalRepo.Value.StampGrants(stamps);

        Log.Information("GrantTransitionService stamped {0} grant(s): [{1}]", stamps.Count,
            string.Join(", ", stamps.Select(stamp => $"{stamp.RenewalId}->{stamp.State}")));

        if (started.Count > 0)
        {
            await NoticeSrv.Value.NotifyStartedAsync(started);
        }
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
