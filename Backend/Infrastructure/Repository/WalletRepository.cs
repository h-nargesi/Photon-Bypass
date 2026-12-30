using Dapper;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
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

    private const string RowAlias2 = "w2";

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

    /// <summary>
    /// The financial-blocking scope (Docs/51 §4, Docs/52 §6): one row per
    /// account of every user in the scope — the payers themselves plus their
    /// dependents who cannot renew (<c>Owner</c> set, forced Dependent by the
    /// DB CHECK) — carrying the applicable causes resolved by payer:
    /// below-floor (the payer's counted balance under their effective floor),
    /// direct cascade (a rejected purchase on the account) and the inherited
    /// cascade cause. A <see langword="null"/> payer list is the periodic
    /// sweep (every payer, batched reads — Docs/52 §6 threshold reads).
    /// </summary>
    public async Task<List<FinancialBlockingRow>> GetFinancialBlockingScope(IReadOnlyCollection<int>? payer_ids)
    {
        var parameters = new DynamicParameters();

        // TINYINT parameters take byte — SqlClient has no sbyte mapping
        parameters.Add("completed", (byte)BalanceStatus.Completed);
        parameters.Add("rejected", (byte)BalanceStatus.Rejected);
        parameters.Add("debit", (short)BalanceDirection.Debit);
        parameters.Add("active", (byte)VpnAccountStatus.Active);
        parameters.Add("blocked", (byte)VpnAccountStatus.Blocked);

        var payer_filter = string.Empty;

        if (payer_ids is { Count: > 0 })
        {
            var id_list = payer_ids.ToArray();

            payer_filter = $"where p.{nameof(PanelUserEntity.Id)} in @payer_ids";
            parameters.Add("payer_ids", id_list);

            // the scoped variant rules the same payers' dependents in
            parameters.Add("dependent_payer_ids", id_list);
        }

        var sql = $"""
                    with Payer as (
                        select p.{nameof(PanelUserEntity.Id)} as PayerId
                             , isnull(p.{nameof(PanelUserEntity.PersonalThreshold)}, g.{nameof(UserGroupEntity.Threshold)}) as Threshold
                             , isnull(b.Balance, 0) as Balance
                             , cast(case when hr.RejectedCount > 0 then 1 else 0 end as bit) as HasRejected
                        from {PanelUserRepository.TableName} p
                        left join {UserGroupRepository.TableName} g on g.{nameof(UserGroupEntity.Id)} = p.{nameof(PanelUserEntity.GroupId)}
                        left join (
                            select {RowAlias}.{nameof(WalletEntity.UserId)},
                                   sum({RowAlias}.{nameof(WalletEntity.Amount)} * {RowAlias}.{nameof(WalletEntity.Direction)}) as Balance
                            from {TableName} {RowAlias}
                            where {CountedRowSql}
                            group by {RowAlias}.{nameof(WalletEntity.UserId)}
                        ) b on b.{nameof(WalletEntity.UserId)} = p.{nameof(PanelUserEntity.Id)}
                        left join (
                            select {RowAlias2}.{nameof(WalletEntity.UserId)}, count(*) as RejectedCount
                            from {TableName} {RowAlias2}
                            where {RowAlias2}.{nameof(WalletEntity.Status)} = @rejected
                              and {RowAlias2}.{nameof(WalletEntity.Direction)} = @debit
                            group by {RowAlias2}.{nameof(WalletEntity.UserId)}
                        ) hr on hr.{nameof(WalletEntity.UserId)} = p.{nameof(PanelUserEntity.Id)}
                        {payer_filter}
                    ),
                    Scope as (
                        select u.{nameof(PanelUserEntity.Id)} as UserId, u.{nameof(PanelUserEntity.Id)} as PayerId
                        from {PanelUserRepository.TableName} u
                        where u.{nameof(PanelUserEntity.Owner)} is null
                          {(payer_ids is { Count: > 0 } ? "and u.Id in @payer_ids" : string.Empty)}
                        union
                        select u.{nameof(PanelUserEntity.Id)} as UserId, u.{nameof(PanelUserEntity.Owner)} as PayerId
                        from {PanelUserRepository.TableName} u
                        where u.{nameof(PanelUserEntity.Owner)} is not null
                          {(payer_ids is { Count: > 0 } ? "and u.Owner in @dependent_payer_ids" : string.Empty)}
                    )
                    select a.{nameof(VpnAccountEntity.Id)} as {nameof(FinancialBlockingRow.VpnAccountId)}
                         , a.{nameof(VpnAccountEntity.Username)}
                         , a.{nameof(VpnAccountEntity.UserId)} as {nameof(FinancialBlockingRow.OwnerUserId)}
                         , s.PayerId
                         , a.{nameof(VpnAccountEntity.Status)} as {nameof(FinancialBlockingRow.AccountStatus)}
                         , cast(case when pr.Threshold is not null and pr.Balance < pr.Threshold then 1 else 0 end as bit) as {nameof(FinancialBlockingRow.BelowFloor)}
                         , cast(case when dr.VpnAccountId is not null then 1 else 0 end as bit) as {nameof(FinancialBlockingRow.DirectCascade)}
                         , cast(case when s.UserId <> s.PayerId and pr.HasRejected = 1 then 1 else 0 end as bit) as {nameof(FinancialBlockingRow.InheritedCascade)}
                    from Scope s
                    join {PanelUserRepository.TableName} u on u.{nameof(PanelUserEntity.Id)} = s.UserId
                    join {VpnAccountRepository.TableName} a on a.{nameof(VpnAccountEntity.UserId)} = s.UserId
                    join Payer pr on pr.PayerId = s.PayerId
                    left join (
                        select distinct r.{nameof(RenewalEntity.VpnAccountId)}
                        from {RenewalRepository.TableName} r
                        join {TableName} w on w.{nameof(WalletEntity.Id)} = r.{nameof(RenewalEntity.WalletDebit)}
                        where w.{nameof(WalletEntity.Status)} = @rejected
                    ) dr on dr.{nameof(RenewalEntity.VpnAccountId)} = a.{nameof(VpnAccountEntity.Id)}
                    where a.{nameof(VpnAccountEntity.Status)} in (@active, @blocked)
                    """;

        var rows = await QueryAsync<FinancialBlockingRow>(sql, parameters);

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
