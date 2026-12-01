using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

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
}
