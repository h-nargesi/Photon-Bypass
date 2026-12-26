using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Application.Plan;

class GrantHeadReader(Lazy<IRenewalRepository> renewal_repo) : IGrantHeadReader
{
    public async Task<Dictionary<int, RenewalEntity>> GetHeadByAccountIds(IEnumerable<int> account_ids)
    {
        var rows = await renewal_repo.Value.GetByAccountIds(account_ids);

        return rows.GroupBy(row => row.VpnAccountId)
            .Select(group => HeadOf([.. group.OrderBy(row => row.Id)]))
            .Where(head => head != null)
            .ToDictionary(head => head!.VpnAccountId, head => head!);
    }

    /// <summary>The same head rule as <c>AccountEntitlementService.MapFacts</c>.</summary>
    internal static RenewalEntity? HeadOf(List<RenewalEntity> ordered_rows)
    {
        return ordered_rows.FirstOrDefault(row => row.State is RenewalState.Queued or RenewalState.Active)
               ?? ordered_rows.LastOrDefault(row => row.State == null);
    }
}
