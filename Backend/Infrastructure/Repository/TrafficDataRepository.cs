using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class TrafficDataRepository(LocalDbContext context)
    : EditableRepository<TrafficDataEntity>(context), ITrafficDataRepository
{
    public async Task<List<TrafficDataEntity>> Fetch(DateTime from)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(TrafficDataEntity.StartSession)} >= @from")
            .WithParameters(new { from }));

        return [.. result];
    }

    public async Task<List<TrafficDataEntity>> Fetch(int account_id, DateTime from)
    {
        var result = await FindAsync(statement => statement
            .Where(
                $"{nameof(TrafficDataEntity.VpnAccountId)} = @account_id and {nameof(TrafficDataEntity.StartSession)} >= @from")
            .WithParameters(new { account_id, from }));

        return [.. result];
    }

    public async Task<List<TrafficDataEntity>> Fetch(int nas_id, IEnumerable<string> session_ids)
    {
        var id_list = session_ids.ToList();

        if (id_list.Count == 0) return [];

        var result = await FindAsync(statement => statement
            .Where(
                $"{nameof(TrafficDataEntity.NasId)} = @nas_id and {nameof(TrafficDataEntity.SessionId)} in @session_ids")
            .WithParameters(new { nas_id, session_ids = id_list }));

        return [.. result];
    }

    public async Task<Dictionary<int, List<TrafficDataEntity>>> Fetch(IEnumerable<int> nas_ids, DateTime from)
    {
        var result = await FindAsync(statement => statement
            .Where(
                $"{nameof(TrafficDataEntity.NasId)} in @nas_ids and {nameof(TrafficDataEntity.StartSession)} >= @from")
            .WithParameters(new { nas_ids, from }));

        return result.GroupBy(k => k.NasId)
            .ToDictionary(k => k.Key, v => v.ToList());
    }

    public async Task<List<TrafficDataEntity>> FetchOpen()
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(TrafficDataEntity.EndSession)} is null"));

        return [.. result];
    }

    public async Task<Dictionary<int, DateTime?>> LastUpdateTime()
    {
        var sql = @$"
select r.{nameof(RealmEntity.Id)}, isnull(d.MinOpenStart, d.LastStart) as LastUpdate
from {RealmRepository.TableName} r
join (
    select n.{nameof(ServerEntity.RealmId)}
        , max({nameof(TrafficDataEntity.StartSession)}) as LastStart
        , min(case when {nameof(TrafficDataEntity.EndSession)} is null then {nameof(TrafficDataEntity.StartSession)} else null end) as MinOpenStart
    from {ServerRepository.TableName} as n
    left join {TableName} as t on n.{nameof(ServerEntity.Id)} = t.{nameof(TrafficDataEntity.NasId)}
    where n.{(nameof(ServerEntity.IsActive))} = 1
    group by n.{nameof(ServerEntity.RealmId)}
) d on r.{nameof(RealmEntity.Id)} = d.{nameof(ServerEntity.RealmId)}
where r.{nameof(RealmEntity.LastTrafficSync)} is null or
    r.{nameof(RealmEntity.LastTrafficSync)} < dateadd(second, @limit, getdate())";

        var min_open_activities = await QueryAsync(sql, new { limit = -RenewalBusiness.UpdateTrafficDataTimeSecondLimit });

        return min_open_activities.Select(x => (RealmId: (int)x.Id, LastUpdate: (DateTime?)x.LastUpdate))
            .ToDictionary(k => k.RealmId, v => v.LastUpdate);
    }

    public async Task<Dictionary<int, int>> GetLastNasId(IEnumerable<int> account_ids, string session_prefix)
    {
        var id_list = account_ids.ToList();

        if (id_list.Count == 0) return [];

        var sql = $@"
select ranked.{nameof(TrafficDataEntity.VpnAccountId)} as VpnAccountId
    , ranked.{nameof(TrafficDataEntity.NasId)} as NasId
from (
    select {nameof(TrafficDataEntity.VpnAccountId)}
        , {nameof(TrafficDataEntity.NasId)}
        , ROW_NUMBER() over (partition by {nameof(TrafficDataEntity.VpnAccountId)}
                              order by {nameof(TrafficDataEntity.Id)} desc) as RowNumber
    from {TableName}
    where {nameof(TrafficDataEntity.VpnAccountId)} in @account_ids
      and {nameof(TrafficDataEntity.SessionId)} like @session_prefix
) ranked
where ranked.RowNumber = 1";

        var result = await QueryAsync<(int VpnAccountId, int NasId)>(sql, new { account_ids = id_list, session_prefix });

        return result.ToDictionary(row => row.VpnAccountId, row => row.NasId);
    }

    public Task<Dictionary<int, long>> GetTrafficSums(IEnumerable<int> account_ids)
    {
        return GetTrafficSumsCore(account_ids, null);
    }

    public Task<Dictionary<int, long>> GetTrafficSums(IEnumerable<int> account_ids, string session_suffix_exclusion)
    {
        return GetTrafficSumsCore(account_ids, session_suffix_exclusion);
    }

    private async Task<Dictionary<int, long>> GetTrafficSumsCore(IEnumerable<int> account_ids, string? session_suffix_exclusion)
    {
        var id_list = account_ids.ToList();

        if (id_list.Count == 0) return [];

        var exclusion = session_suffix_exclusion == null
            ? ""
            : $"and {nameof(TrafficDataEntity.SessionId)} not like @exclusion";

        var sql = $@"
select {nameof(TrafficDataEntity.VpnAccountId)} as VpnAccountId
    , sum(cast({nameof(TrafficDataEntity.DataIn)} as bigint) + cast({nameof(TrafficDataEntity.DataOut)} as bigint)) as TotalBytes
from {TableName}
where {nameof(TrafficDataEntity.VpnAccountId)} in @account_ids
  {exclusion}
group by {nameof(TrafficDataEntity.VpnAccountId)}";

        var result = await QueryAsync<(int VpnAccountId, long TotalBytes)>(sql,
            new
            {
                account_ids = id_list,
                exclusion = session_suffix_exclusion == null ? null : "%" + session_suffix_exclusion,
            });

        return result.ToDictionary(row => row.VpnAccountId, row => row.TotalBytes);
    }
}