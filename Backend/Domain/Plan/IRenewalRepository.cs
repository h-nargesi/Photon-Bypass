using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface IRenewalRepository : IEditableRepository<RenewalEntity>
{
    Task<RenewalEntity?> GetByWalletCredit(int wallet_id);

    Task<Dictionary<int, RenewalEntity>> GetLatestByAccountIds(IEnumerable<int> account_ids);

    /// <summary>
    /// Every plan purchase of a payer whose debit row carries
    /// <paramref name="debit_status"/>, newest-first by the debit row id
    /// (Docs/15 review phase, D2 — the cascade walks them in this order).
    /// </summary>
    Task<List<PurchaseDebitRow>> GetPurchasesByDebitStatus(int user_id, BalanceStatus debit_status);

    /// <summary>The subset of <paramref name="account_ids"/> that has at least one rejected purchase (any payer).</summary>
    Task<HashSet<int>> GetAccountIdsWithRejectedPurchase(IEnumerable<int> account_ids);

    /// <summary>
    /// Newest renewals. A null limit is unlimited and sorts as the largest
    /// value; a renewal without a wallet debit has no price and sorts last.
    /// </summary>
    Task<List<RenewalReportRow>> Search(string? username, string? sort, int take);
}

public class RenewalReportRow
{
    public int Id { get; set; }

    public string Username { get; set; } = "";

    public byte? Connections { get; set; }

    public short? Days { get; set; }

    public long? TrafficBytes { get; set; }

    public int? Bandwidth { get; set; }

    /// <summary>Debit amount; null for a renewal without a wallet debit.</summary>
    public int? Price { get; set; }

    public DateTime Created { get; set; }

    /// <summary>Display form of <see cref="Created"/>, filled by the application.</summary>
    public string CreatedTitle { get; set; } = "";
}
