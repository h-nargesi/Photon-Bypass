using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Tools;

namespace PhotonBypass.Infra.Repository;

class RenewalRepository(LocalDbContext context) : EditableRepository<RenewalEntity>(context), IRenewalRepository
{
    public async Task<RenewalEntity?> GetByWalletCredit(int wallet_id)
    {
        var renewals = await FindAsync(statement => statement
            .Where($"{nameof(RenewalEntity.WalletCredit)} = @wallet_id")
            .WithParameters(new { wallet_id }));

        return renewals.FirstOrDefault();
    }

    public async Task<Dictionary<int, RenewalEntity>> GetLatestByAccountIds(IEnumerable<int> account_ids)
    {
        var id_list = account_ids.ToList();

        if (id_list.Count == 0) return [];

        // a window function keeps the read O(1) rows per account: loading the
        // whole renewal history and reducing it in memory ran on every
        // collector cycle (Docs/14 M31)
        var sql = $"""
                   select *
                   from (
                       select renewal.*,
                              ROW_NUMBER() over (
                                  partition by renewal.{nameof(RenewalEntity.VpnAccountId)}
                                  order by renewal.{nameof(RenewalEntity.Id)} desc) as RowNumber
                       from {TableName} renewal
                       where renewal.{nameof(RenewalEntity.VpnAccountId)} in @account_ids
                   ) ranked
                   where ranked.RowNumber = 1
                   """;

        var result = await QueryAsync<RenewalEntity>(sql, new { account_ids = id_list });

        return result.ToDictionary(renewal => renewal.VpnAccountId);
    }

    public async Task<Dictionary<int, DateTime>> GetFirstTrafficSessionStarts(IEnumerable<int> renewal_ids)
    {
        var id_list = renewal_ids.Distinct().ToArray();

        if (id_list.Length == 0) return [];

        var traffic_table = EntityExtensions.GetTableName<TrafficDataEntity>();
        var sql = $"""
                   SELECT renewal.{nameof(RenewalEntity.Id)} AS RenewalId
                          , MIN(traffic.{nameof(TrafficDataEntity.StartSession)}) AS StartSession
                   FROM {TableName} renewal
                   JOIN {traffic_table} traffic
                     ON traffic.{nameof(TrafficDataEntity.VpnAccountId)} = renewal.{nameof(RenewalEntity.VpnAccountId)}
                    AND traffic.{nameof(TrafficDataEntity.StartSession)} >= coalesce(renewal.{nameof(RenewalEntity.StartAt)}, renewal.{nameof(RenewalEntity.Created)})
                   WHERE renewal.{nameof(RenewalEntity.Id)} IN @renewal_ids
                     AND renewal.{nameof(RenewalEntity.FirstAuth)} = 1
                     AND renewal.{nameof(RenewalEntity.ActivationDate)} IS NULL
                   GROUP BY renewal.{nameof(RenewalEntity.Id)}
                   """;

        var rows = await QueryAsync<(int RenewalId, DateTime StartSession)>(sql, new { renewal_ids = id_list });

        return rows.ToDictionary(row => row.RenewalId, row => row.StartSession);
    }

    public async Task<List<int>> GetLiveGrantAccountIds()
    {
        // a List, not a byte[]: Dapper expands an enumerable into an IN list, but
        // sends a byte array as one binary value
        var live = new List<byte> { (byte)RenewalState.Queued, (byte)RenewalState.Active };

        return [.. await QueryAsync<int>($"""
                   select distinct {nameof(RenewalEntity.VpnAccountId)}
                   from {TableName}
                   where {nameof(RenewalEntity.State)} in @live
                   """, new { live })];
    }

    public async Task<List<int>> StampGrants(IEnumerable<GrantStamp> stamps)
    {
        var stamp_list = stamps.ToList();

        if (stamp_list.Count == 0) return [];

        // the deadline is rewritten only while the grant still waits: once the activation
        // job has stamped the activation, the stored date is the real expiry. The write is
        // conditional on the previous state, so a second stamper that raced the first one
        // changes nothing and gets no id back (no duplicate notice). Dapper runs a list of
        // parameter sets one statement at a time, so each stamp is its own round trip.
        var sql = $"""
                   update {TableName}
                   set    {nameof(RenewalEntity.State)} = @{nameof(GrantStamp.State)},
                          {nameof(RenewalEntity.StartAt)} = coalesce({nameof(RenewalEntity.StartAt)}, @{nameof(GrantStamp.StartAt)}),
                          {nameof(RenewalEntity.UsageAtStart)} = coalesce({nameof(RenewalEntity.UsageAtStart)}, @{nameof(GrantStamp.UsageAtStart)}),
                          {nameof(RenewalEntity.ExpirationDate)} = case
                              when @{nameof(GrantStamp.PendingDeadline)} is not null
                                   and {nameof(RenewalEntity.ActivationDate)} is null
                              then @{nameof(GrantStamp.PendingDeadline)}
                              else {nameof(RenewalEntity.ExpirationDate)}
                          end
                   output inserted.{nameof(RenewalEntity.Id)}
                   where  {nameof(RenewalEntity.Id)} = @{nameof(GrantStamp.RenewalId)}
                      and {nameof(RenewalEntity.State)} = @{nameof(GrantStamp.FromState)}
                   """;

        var changed = new List<int>();

        foreach (var stamp in stamp_list)
        {
            changed.AddRange(await QueryAsync<int>(sql, stamp));
        }

        return changed;
    }

    public async Task<List<RenewalEntity>> GetByAccountIds(IEnumerable<int> account_ids)
    {
        var id_list = account_ids.ToList();

        if (id_list.Count == 0) return [];

        var result = await FindAsync(statement => statement
            .Where($"{nameof(RenewalEntity.VpnAccountId)} in @account_ids")
            .WithParameters(new { account_ids = id_list }));

        return result.OrderBy(renewal => renewal.Id).ToList();
    }

    public async Task<List<RenewalEntity>> GetTimelineByAccount(int account_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(RenewalEntity.VpnAccountId)} = @account_id")
            .WithParameters(new { account_id }));

        return result.OrderBy(renewal => renewal.Id).ToList();
    }

    public async Task<List<PurchaseDebitRow>> GetPurchasesByDebitStatus(int user_id, BalanceStatus debit_status)
    {
        var sql = $"""
                   select w.{nameof(WalletEntity.Id)} as {nameof(PurchaseDebitRow.DebitId)}
                          , w.{nameof(WalletEntity.Amount)}
                          , w.{nameof(WalletEntity.InvoiceCode)}
                          , va.{nameof(VpnAccountEntity.Id)} as {nameof(PurchaseDebitRow.VpnAccountId)}
                          , va.{nameof(VpnAccountEntity.Username)}
                          , va.{nameof(VpnAccountEntity.Status)} as {nameof(PurchaseDebitRow.AccountStatus)}
                          , va.{nameof(VpnAccountEntity.UserId)} as {nameof(PurchaseDebitRow.OwnerUserId)}
                   from {WalletRepository.TableName} w
                   join {TableName} rn on rn.{nameof(RenewalEntity.WalletDebit)} = w.{nameof(WalletEntity.Id)}
                   join {VpnAccountRepository.TableName} va on va.{nameof(VpnAccountEntity.Id)} = rn.{nameof(RenewalEntity.VpnAccountId)}
                   where w.{nameof(WalletEntity.UserId)} = @user_id
                     and w.{nameof(WalletEntity.Direction)} = @debit
                     and w.{nameof(WalletEntity.Status)} = @debit_status
                   order by w.{nameof(WalletEntity.Id)} desc
                   """;

        var result = await QueryAsync<PurchaseDebitRow>(sql, new { user_id, debit = (short)BalanceDirection.Debit, debit_status = (byte)debit_status });

        return [.. result];
    }

    public async Task<HashSet<int>> GetAccountIdsWithRejectedPurchase(IEnumerable<int> account_ids)
    {
        var id_list = account_ids.ToArray();

        if (id_list.Length < 1)
        {
            return [];
        }

        var sql = $"""
                   select distinct va.{nameof(VpnAccountEntity.Id)}
                   from {VpnAccountRepository.TableName} va
                   join {TableName} rn on rn.{nameof(RenewalEntity.VpnAccountId)} = va.{nameof(VpnAccountEntity.Id)}
                   join {WalletRepository.TableName} w on w.{nameof(WalletEntity.Id)} = rn.{nameof(RenewalEntity.WalletDebit)}
                   where va.{nameof(VpnAccountEntity.Id)} in @account_ids
                     and w.{nameof(WalletEntity.Direction)} = @debit
                     and w.{nameof(WalletEntity.Status)} = @rejected
                   """;

        var result = await QueryAsync<int>(sql, new { account_ids = id_list, debit = (short)BalanceDirection.Debit, rejected = (byte)BalanceStatus.Rejected });

        return [.. result];
    }

    public async Task<List<RenewalReportRow>> Search(string? username, string? sort, int take)
    {
        // A null limit is unlimited and sorts as the largest value; a renewal
        // without a wallet debit has no price and sorts last.
        var order = sort switch
        {
            "connections" => "CASE WHEN r.SimultaneousUser IS NULL THEN 1 ELSE 0 END DESC, r.SimultaneousUser DESC",
            "days" => "CASE WHEN r.TimeLimitInDays IS NULL THEN 1 ELSE 0 END DESC, r.TimeLimitInDays DESC",
            "traffic" => "CASE WHEN r.TrafficLimit IS NULL THEN 1 ELSE 0 END DESC, r.TrafficLimit DESC",
            "bandwidth" => "CASE WHEN r.RateLimitInMeg IS NULL THEN 1 ELSE 0 END DESC, r.RateLimitInMeg DESC",
            "price" => "CASE WHEN w.Amount IS NULL THEN 1 ELSE 0 END, w.Amount DESC",
            _ => "r.Created DESC, r.Id DESC",
        };

        var sql = $"""
                    SELECT TOP (@take)
                        r.Id,
                        v.Username,
                        r.SimultaneousUser AS Connections,
                        r.TimeLimitInDays AS Days,
                        r.TrafficLimit AS TrafficBytes,
                        r.RateLimitInMeg AS Bandwidth,
                        w.Amount AS Price,
                        r.Created
                    FROM Renewal r
                    JOIN VpnAccount v ON v.Id = r.VpnAccountId
                    LEFT JOIN Wallet w ON w.Id = r.WalletDebit
                    WHERE (@username IS NULL OR v.Username LIKE @username ESCAPE '\')
                    ORDER BY {order}
                    """;

        var rows = await QueryAsync<RenewalReportRow>(sql, new
        {
            take = Math.Clamp(take, 1, 200),
            username = string.IsNullOrWhiteSpace(username) ? null : $"%{EscapeLike(username.Trim())}%",
        });

        return rows.ToList();
    }

    public async Task<List<PendingFirstAuthRow>> GetPendingFirstAuth()
    {
        // Docs/39 D7, amended Docs/50 D8 (2026-12-26): the HEAD of each account — the first
        // live row (Active, or the legacy NULL row) — when it is a pending first-auth grant.
        // The latest renewal is no longer the head once a grant is queued behind it, and a
        // queued first-auth grant must never be activated by the sessions of the grant ahead.
        // Active accounts only: a swept one can no longer authenticate, so its end-time never appears.
        var live = new List<byte> { (byte)RenewalState.Queued, (byte)RenewalState.Active };

        var sql = $"""
                   SELECT rn.{nameof(RenewalEntity.Id)} AS {nameof(PendingFirstAuthRow.RenewalId)}
                          , va.{nameof(VpnAccountEntity.Id)} AS {nameof(PendingFirstAuthRow.AccountId)}
                          , va.{nameof(VpnAccountEntity.Username)}
                          , va.{nameof(VpnAccountEntity.RealmId)}
                          , coalesce(rn.{nameof(RenewalEntity.StartAt)}, rn.{nameof(RenewalEntity.Created)}) AS {nameof(PendingFirstAuthRow.RenewalCreated)}
                          , rn.{nameof(RenewalEntity.TimeLimitInDays)} AS {nameof(PendingFirstAuthRow.Days)}
                          , rn.{nameof(RenewalEntity.TrafficLimit)} AS {nameof(PendingFirstAuthRow.TrafficBytes)}
                          , rn.{nameof(RenewalEntity.RateLimitInMeg)} AS {nameof(PendingFirstAuthRow.Rate)}
                          , rn.{nameof(RenewalEntity.RateLimitBurstInMeg)} AS {nameof(PendingFirstAuthRow.Burst)}
                          , rn.{nameof(RenewalEntity.SimultaneousUser)} AS {nameof(PendingFirstAuthRow.Connections)}
                   FROM {TableName} rn
                   JOIN {VpnAccountRepository.TableName} va ON va.{nameof(VpnAccountEntity.Id)} = rn.{nameof(RenewalEntity.VpnAccountId)}
                   WHERE rn.{nameof(RenewalEntity.FirstAuth)} = 1
                     AND rn.{nameof(RenewalEntity.ActivationDate)} IS NULL
                     AND va.{nameof(VpnAccountEntity.Status)} = @active
                     AND rn.{nameof(RenewalEntity.Id)} = coalesce(
                         -- a sequential head wins: the first live sequential row, when it is Active
                         (SELECT MIN(s.{nameof(RenewalEntity.Id)})
                          FROM {TableName} s
                          WHERE s.{nameof(RenewalEntity.VpnAccountId)} = rn.{nameof(RenewalEntity.VpnAccountId)}
                            AND s.{nameof(RenewalEntity.State)} IN @live
                            AND s.{nameof(RenewalEntity.State)} = @head
                            AND NOT EXISTS (SELECT 1 FROM {TableName} q
                                            WHERE q.{nameof(RenewalEntity.VpnAccountId)} = s.{nameof(RenewalEntity.VpnAccountId)}
                                              AND q.{nameof(RenewalEntity.State)} IN @live
                                              AND q.{nameof(RenewalEntity.Id)} < s.{nameof(RenewalEntity.Id)})),
                         -- otherwise the legacy head: the account's last NULL row, while no sequential row is live
                         (SELECT MAX(l.{nameof(RenewalEntity.Id)})
                          FROM {TableName} l
                          WHERE l.{nameof(RenewalEntity.VpnAccountId)} = rn.{nameof(RenewalEntity.VpnAccountId)}
                            AND l.{nameof(RenewalEntity.State)} IS NULL
                            AND NOT EXISTS (SELECT 1 FROM {TableName} q
                                            WHERE q.{nameof(RenewalEntity.VpnAccountId)} = l.{nameof(RenewalEntity.VpnAccountId)}
                                              AND q.{nameof(RenewalEntity.State)} IN @live)))
                   """;

        var rows = await QueryAsync<PendingFirstAuthRow>(sql,
            new { active = (byte)VpnAccountStatus.Active, head = (byte)RenewalState.Active, live });

        return [.. rows];
    }

    /// <summary>The renewals of the given ids, oldest first (Docs/50 D8: the read-back re-reads its rows by id).</summary>
    public async Task<List<RenewalEntity>> GetByIds(IEnumerable<int> renewal_ids)
    {
        var id_list = renewal_ids.Distinct().ToList();

        if (id_list.Count == 0) return [];

        var result = await FindAsync(statement => statement
            .Where($"{nameof(RenewalEntity.Id)} in @renewal_ids")
            .WithParameters(new { renewal_ids = id_list }));

        return [.. result.OrderBy(renewal => renewal.Id)];
    }

    /// <summary>
    /// Stamps <see cref="RenewalEntity.AppliedAt"/> once, after a successful push (Docs/50 D8).
    /// Column-scoped and idempotent: a row already stamped keeps its first stamp.
    /// </summary>
    public Task<int> MarkApplied(int renewal_id, DateTime applied_at)
    {
        return ExecuteAsync($"""
                   update {TableName}
                   set    {nameof(RenewalEntity.AppliedAt)} = @{nameof(applied_at)}
                   where  {nameof(RenewalEntity.Id)} = @{nameof(renewal_id)}
                      and {nameof(RenewalEntity.AppliedAt)} is null
                   """, new { renewal_id, applied_at });
    }

    /// <summary>Neutralizes the LIKE wildcards in a user-typed fragment.</summary>
    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("[", @"\[");
}
