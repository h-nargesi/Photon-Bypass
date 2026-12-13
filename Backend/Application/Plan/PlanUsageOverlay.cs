using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Application.Plan;

public static class PlanUsageOverlay
{
    public static async Task Apply(IEnumerable<UserAccountOverviewModel> accounts, IPlanUsageReader usage_reader)
    {
        var planned_accounts = accounts.Where(account => account.HasPlan).ToList();

        if (planned_accounts.Count == 0) return;

        var usage_by_account = await usage_reader.GetUsage(planned_accounts.Select(account => account.AccountId));

        foreach (var account in planned_accounts)
        {
            if (!usage_by_account.TryGetValue(account.AccountId, out var usage)) continue;

            account.TrafficUsed = usage.TrafficUsed;
            account.TrafficLeft = usage.TrafficLeft;
            account.LastConnectTime = usage.LastActiveTime;
            account.ExpirationDate = usage.ExpirationDate;
        }
    }
}
