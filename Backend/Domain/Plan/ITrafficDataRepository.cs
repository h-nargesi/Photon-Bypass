using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface ITrafficDataRepository : IEditableRepository<TrafficDataEntity>
{
    Task<List<TrafficDataEntity>> Fetch(DateTime from);

    Task<List<TrafficDataEntity>> Fetch(int account_id, DateTime from);

    Task<List<TrafficDataEntity>> Fetch(int nas_id, IEnumerable<string> session_ids);

    Task<Dictionary<int, List<TrafficDataEntity>>> Fetch(IEnumerable<int> nas_ids, DateTime from);

    Task<List<TrafficDataEntity>> FetchOpen();

    Task<Dictionary<int, DateTime?>> LastUpdateTime();

    Task<Dictionary<int, int>> GetLastNasId(IEnumerable<int> account_ids, string session_prefix);

    /// <summary>SUM(DataIn + DataOut) per account, including all rows.</summary>
    Task<Dictionary<int, long>> GetTrafficSums(IEnumerable<int> account_ids);

    /// <summary>SUM(DataIn + DataOut) per account, excluding rows ending in the given marker.</summary>
    Task<Dictionary<int, long>> GetTrafficSums(IEnumerable<int> account_ids, string session_suffix_exclusion);
}
