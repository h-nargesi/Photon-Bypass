using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class HistoryRepository(LocalDbContext context, Lazy<IPanelUserRepository> panel_user_repo) : EditableRepository<HistoryEntity>(context), IHistoryRepository
{
    public async Task<List<HistoryEntity>> GetHistory(int user_id, DateTime? from, DateTime? to)
    {
        // newest first — the listing order of the all-records read (Docs/43 D5)
        var result = await FindAsync(statement => statement
            .Where($"""
                    {nameof(HistoryEntity.Target)} = @user_id
                        and (@from is null or {nameof(HistoryEntity.Created)} >= @from)
                        and (@to is null or {nameof(HistoryEntity.Created)} <= @to)
                    """)
            .OrderBy($"{nameof(HistoryEntity.Id)} desc")
            .WithParameters(new { user_id, from, to }));

        return [.. result];
    }

    public async Task<(List<HistoryEntity> Rows, int TotalCount)> GetAllHistory(DateTime? from, DateTime? to, string? search, int page, int page_size)
    {
        // the join is part of the search contract (Docs/43 D4): the target
        // user's username is a searchable column, and a row of a deactivated
        // user stays visible here (no status filter, no GetActiveUser)
        var where = $"""
                     (@from is null or h.{nameof(HistoryEntity.Created)} >= @from)
                         and (@to is null or h.{nameof(HistoryEntity.Created)} <= @to)
                         and (@search is null
                              or h.{nameof(HistoryEntity.Title)} like @search
                              or h.{nameof(HistoryEntity.Description)} like @search
                              or h.{nameof(HistoryEntity.Value)} like @search
                              or pu.{nameof(PanelUserEntity.Username)} like @search)
                     """;

        var parameters = new { from, to, search = search == null ? null : $"%{search}%" };

        var total = await ExecuteScalarAsync<int>(
            $"""
             select count(*)
             from {TableName} h
                 join {PanelUserRepository.TableName} pu on pu.{nameof(PanelUserEntity.Id)} = h.{nameof(HistoryEntity.Target)}
             where {where}
             """,
            parameters);

        var sql = $"""
                   select h.*
                   from {TableName} h
                       join {PanelUserRepository.TableName} pu on pu.{nameof(PanelUserEntity.Id)} = h.{nameof(HistoryEntity.Target)}
                   where {where}
                   order by h.{nameof(HistoryEntity.Id)} desc
                   offset @skip rows fetch next @take rows only
                   """;

        var rows = await QueryAsync<HistoryEntity>(sql,
            new { from, to, parameters.search, skip = (page - 1) * page_size, take = page_size });

        return ([.. rows], total);
    }

    public async Task<Dictionary<int, HistoryEntity>> GetLastByTitle(string title)
    {
        var sql = $"""
                   select h.*
                   from {TableName} h
                   join (select {nameof(HistoryEntity.Target)} as PanelUserId, max({nameof(HistoryEntity.Id)}) as LastId
                         from {TableName}
                         where {nameof(HistoryEntity.Title)} = @title
                         group by {nameof(HistoryEntity.Target)}) last
                        on h.{nameof(HistoryEntity.Id)} = last.LastId
                   """;

        var result = await QueryAsync<HistoryEntity>(sql, new { title });

        return result.ToDictionary(h => h.Target);
    }

    public async Task<HistoryEntity?> GetLastByTitle(int user_id, string title)
    {
        var sql = $"""
                   select top 1 *
                   from {TableName}
                   where {nameof(HistoryEntity.Title)} = @title
                       and {nameof(HistoryEntity.Target)} = @user_id
                   order by {nameof(HistoryEntity.Id)} desc
                   """;

        var result = await QueryAsync<HistoryEntity>(sql, new { user_id, title });

        return result.FirstOrDefault();
    }

    public async Task Save(string issuer_name, HistoryEntity entity)
    {
        entity.Issuer = await panel_user_repo.Value.GetActiveUserId(issuer_name);
        await Save(entity);
    }
}
