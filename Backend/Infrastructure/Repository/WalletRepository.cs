using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class WalletRepository(LocalDbContext context) : EditableRepository<WalletEntity>(context), IWalletRepository
{
    /// <summary>
    /// Counted-row rule (Docs/52 §0): only <see cref="BalanceStatus.Completed"/>
    /// and <see cref="BalanceStatus.Rejected"/> rows count — rejecting a
    /// purchase does not return money (Docs/15 D1) — and a
    /// <see cref="BalanceStatus.Verifying"/> receipt never counts: submitting
    /// evidence has zero financial effect until the admin approves it. The
    /// strict balance of the old rule is now the only balance (S == B).
    /// </summary>
    private const string RowAlias = "w";

    private static readonly string CountedRowSql = $"""
                                                   ({RowAlias}.{nameof(WalletEntity.Status)} in ({(sbyte)BalanceStatus.Completed}, {(sbyte)BalanceStatus.Rejected}))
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
        // One scan for the hourly sweep (Docs/28 D4, amended Docs/56 D4):
        // every user of every group — the threshold is mandatory since the
        // finance migration, so no "null = sweep off" filter exists anymore —
        // flagged when their counted balance is below the group floor. Users
        // with no wallet rows count as balance 0.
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
                        group by {RowAlias}.{nameof(WalletEntity.UserId)}
                    ) b on b.{nameof(WalletEntity.UserId)} = u.{nameof(PanelUserEntity.Id)}
                    """;

        var rows = await QueryAsync<GroupSweepRow>(sql);

        return [.. rows];
    }

    public Task<int> GetBalance(int user_id)
    {
        var sql = $"""
                   select isnull(sum({RowAlias}.{nameof(WalletEntity.Amount)} * {RowAlias}.{nameof(WalletEntity.Direction)}), 0) as Balance
                   from {TableName} {RowAlias}
                   where {RowAlias}.{nameof(WalletEntity.UserId)} = @user_id
                     and {CountedRowSql}
                   """;

        return ExecuteScalarAsync<int>(sql, new { user_id });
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

        var result = await QueryAsync(sql, new { user_ids = id_list });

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
