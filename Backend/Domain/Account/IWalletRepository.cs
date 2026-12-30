using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Account;

public interface IWalletRepository : IEditableRepository<WalletEntity>
{
    Task<List<WalletEntity>> GetTransactions(int user_id);

    Task<List<WalletEntity>> GetInvoice(string target, int code);

    /// <summary>
    /// Newest-first wallet ledger page for one panel user (Docs/20 phase 3):
    /// server-side paging over the append-only rows.
    /// </summary>
    Task<(List<WalletEntity> Rows, int TotalCount)> GetHistory(int user_id, int page, int page_size);

    Task<Dictionary<int, int>> GetWalletsAmount(IEnumerable<int> ids);

    /// <summary>
    /// Every user whose group has a numeric threshold (Docs/28 D4), flagged
    /// when their counted balance is below it. A null group or a null
    /// threshold is the sweep being off, so those users are absent.
    /// </summary>
    Task<List<GroupSweepRow>> GetUserGroupSweep();

    /// <summary>
    /// The counted balance of one user (Docs/52 §0): Completed and Rejected
    /// rows count, a Verifying receipt never does — evidence has zero
    /// financial effect until approval. The old strict balance is now the
    /// only balance (S == B).
    /// </summary>
    Task<int> GetBalance(int user_id);

    /// <summary>Counted balance per user (the same rule); users without rows are absent.</summary>
    Task<Dictionary<int, int>> GetBalances(IEnumerable<int> user_ids);

    /// <summary>CAS: moves every wallet row of one invoice in a direction from one status to another; returns the affected count.</summary>
    Task<int> SetInvoiceRowsStatus(int invoice_code, BalanceDirection direction, BalanceStatus from, BalanceStatus to);

    /// <summary>CAS: moves the given wallet rows from one status to another; returns the affected count.</summary>
    Task<int> SetRowsStatus(IEnumerable<int> ids, BalanceStatus from, BalanceStatus to);
}
