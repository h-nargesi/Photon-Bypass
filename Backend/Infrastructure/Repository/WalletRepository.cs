using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class WalletRepository(LocalDbContext context) : EditableRepository<WalletEntity>(context), IWalletRepository
{
    /// <summary>
    /// Counted-row rule (Docs/15 review phase, note 4): Completed and Rejected
    /// rows always count — rejecting a purchase does not return money (D1) —
    /// and a Verifying row counts only while its user has no rejected
    /// purchase: once one exists, every unreviewed receipt waits for the
    /// admin (D7).
    /// </summary>
    private const string RowAlias = "w";

    private static readonly string CountedRowSql = $"""
                                                   ({RowAlias}.{nameof(WalletEntity.Status)} in ({(sbyte)BalanceStatus.Completed}, {(sbyte)BalanceStatus.Rejected})
                                                    or ({RowAlias}.{nameof(WalletEntity.Status)} = {(sbyte)BalanceStatus.Verifying} and @include_verifying = 1
                                                        and not exists (select 1 from {TableName} r
                                                                        where r.{nameof(WalletEntity.UserId)} = {RowAlias}.{nameof(WalletEntity.UserId)}
                                                                          and r.{nameof(WalletEntity.Status)} = {(sbyte)BalanceStatus.Rejected})))
                                                   """;

    public async Task<List<WalletEntity>> GetTransactions(int user_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(WalletEntity.UserId)} = @user_id")
            .WithParameters(new { user_id }));

        return [.. result];
    }

    public async Task<List<WalletEntity>> GetInvoice(string target, int code)
    {
        var sql = $"""
                   select w.*
                   from {TableName} w
                   join {PanelUserRepository.TableName} a on w.{nameof(WalletEntity.UserId)} = a.{nameof(PanelUserEntity.Id)}
                   where w.{nameof(WalletEntity.InvoiceCode)} = @code
                     and a.{nameof(PanelUserEntity.Username)} = @target
                   """;

        var result = await QueryAsync<WalletEntity>(sql, new { target, code });

        return [..result];
    }

    public async Task<(List<WalletEntity> Rows, int TotalCount)> GetHistory(int user_id, int page, int page_size)
    {
        var total = await ExecuteScalarAsync<int>(
            $"""
             select count(*) as Total
             from {TableName}
             where {nameof(WalletEntity.UserId)} = @user_id
             """,
            new { user_id });

        var sql = $"""
                   select *
                   from {TableName}
                   where {nameof(WalletEntity.UserId)} = @user_id
                   order by {nameof(WalletEntity.Id)} desc
                   offset @skip rows fetch next @take rows only
                   """;

        var rows = await QueryAsync<WalletEntity>(sql, new { user_id, skip = (page - 1) * page_size, take = page_size });

        return ([.. rows], total);
    }

    public async Task<Dictionary<int, int>> GetWalletsAmount(IEnumerable<int> ids)
    {
        var id_list = ids.ToArray();

        if (id_list.Length < 1)
        {
            return [];
        }

        var sql = $"""
                   select {nameof(WalletEntity.Id)}, {nameof(WalletEntity.Amount)} * {nameof(WalletEntity.Direction)} as Amount
                   from {TableName}
                   where {nameof(WalletEntity.Id)} in @ids
                   """;

        var result = await QueryAsync(sql, new { ids = id_list });

        return result.ToDictionary(k => (int)k.Id, v => (int)v.Amount);
    }

    public async Task<List<GroupSweepRow>> GetUserGroupSweep()
    {
        // One scan for the hourly sweep (Docs/28 D4): every user ruled by a
        // numeric group threshold, flagged when their counted balance is below
        // it. Users with no wallet rows count as balance 0. The group filter
        // sits inside the balance subquery so only ruled users are aggregated.
        var sql = $"""
                   select u.{nameof(PanelUserEntity.Id)} as {nameof(GroupSweepRow.UserId)}
                        , cast(case when isnull(b.Balance, 0) < g.{nameof(UserGroupEntity.Threshold)} then 1 else 0 end as bit) as {nameof(GroupSweepRow.Below)}
                   from {PanelUserRepository.TableName} u
                   inner join {UserGroupRepository.TableName} g on g.{nameof(UserGroupEntity.Id)} = u.{nameof(PanelUserEntity.GroupId)}
                   left join (
                       select {RowAlias}.{nameof(WalletEntity.UserId)},
                              sum({RowAlias}.{nameof(WalletEntity.Amount)} * {RowAlias}.{nameof(WalletEntity.Direction)}) as Balance
                       from {TableName} {RowAlias}
                       inner join {PanelUserRepository.TableName} pu on pu.{nameof(PanelUserEntity.Id)} = {RowAlias}.{nameof(WalletEntity.UserId)}
                       inner join {UserGroupRepository.TableName} pg on pg.{nameof(UserGroupEntity.Id)} = pu.{nameof(PanelUserEntity.GroupId)}
                       where {CountedRowSql}
                         and pg.{nameof(UserGroupEntity.Threshold)} is not null
                       group by {RowAlias}.{nameof(WalletEntity.UserId)}
                   ) b on b.{nameof(WalletEntity.UserId)} = u.{nameof(PanelUserEntity.Id)}
                   where g.{nameof(UserGroupEntity.Threshold)} is not null
                   """;

        var rows = await QueryAsync<GroupSweepRow>(sql, new { include_verifying = 1 });

        return [.. rows];
    }

    public Task<int> GetBalance(int user_id, bool include_verifying = true)
    {
        var sql = $"""
                   select isnull(sum({RowAlias}.{nameof(WalletEntity.Amount)} * {RowAlias}.{nameof(WalletEntity.Direction)}), 0) as Balance
                   from {TableName} {RowAlias}
                   where {RowAlias}.{nameof(WalletEntity.UserId)} = @user_id
                     and {CountedRowSql}
                   """;

        return ExecuteScalarAsync<int>(sql, new { user_id, include_verifying = include_verifying ? 1 : 0 });
    }

    public async Task<Dictionary<int, int>> GetBalances(IEnumerable<int> user_ids)
    {
        var id_list = user_ids.ToArray();

        if (id_list.Length < 1)
        {
            return [];
        }

        var sql = $"""
                   select {RowAlias}.{nameof(WalletEntity.UserId)}, sum({RowAlias}.{nameof(WalletEntity.Amount)} * {RowAlias}.{nameof(WalletEntity.Direction)}) as Balance
                   from {TableName} {RowAlias}
                   where {RowAlias}.{nameof(WalletEntity.UserId)} in @user_ids
                     and {CountedRowSql}
                   group by {RowAlias}.{nameof(WalletEntity.UserId)}
                   """;

        var result = await QueryAsync(sql, new { user_ids = id_list, include_verifying = 1 });

        return result.ToDictionary(k => (int)k.UserId, v => (int)v.Balance);
    }

    public Task<int> SetInvoiceRowsStatus(int invoice_code, BalanceDirection direction, BalanceStatus from, BalanceStatus to)
    {
        var sql = $"""
                   update {TableName}
                   set {nameof(WalletEntity.Status)} = @to
                   where {nameof(WalletEntity.InvoiceCode)} = @invoice_code
                     and {nameof(WalletEntity.Direction)} = @direction
                     and {nameof(WalletEntity.Status)} = @from
                   """;

        return ExecuteAsync(sql, new { invoice_code, direction = (short)direction, from = (byte)from, to = (byte)to });
    }

    public Task<int> SetRowsStatus(IEnumerable<int> ids, BalanceStatus from, BalanceStatus to)
    {
        var id_list = ids.ToArray();

        if (id_list.Length < 1)
        {
            return Task.FromResult(0);
        }

        var sql = $"""
                   update {TableName}
                   set {nameof(WalletEntity.Status)} = @to
                   where {nameof(WalletEntity.Id)} in @ids
                     and {nameof(WalletEntity.Status)} = @from
                   """;

        return ExecuteAsync(sql, new { ids = id_list, from = (byte)from, to = (byte)to });
    }
}
