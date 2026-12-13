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

    /// <summary>
    /// SUM(DataIn + DataOut) per account, excluding the rows whose SessionId
    /// ends with <paramref name="session_suffix_exclusion"/> (the re-baseline
    /// legacy marker — Docs/46 D2/D4: the sum without it stays equal to the
    /// renewal's TrafficUsed column, which the legacy rows deliberately offset).
    /// </summary>
    Task<Dictionary<int, long>> GetTrafficSums(IEnumerable<int> account_ids, string session_suffix_exclusion);
}
