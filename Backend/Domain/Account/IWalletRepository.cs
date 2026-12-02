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
    /// Users whose group has a numeric threshold and whose counted balance is below it (Docs/28).
    /// A null group or a null threshold is the sweep being off, so those users are absent.
    /// </summary>
    Task<List<int>> GetUserIdsBelowGroupThreshold();

    /// <summary>Users whose group has a numeric threshold — the only users the hourly sweep may touch.</summary>
    Task<List<int>> GetUserIdsWithGroupThreshold();

    /// <summary>
    /// Counted balance of one user (Docs/15 review phase, note 4): Completed
    /// and Rejected rows always count; Verifying rows count while
    /// <paramref name="include_verifying"/> is set and the user has no
    /// rejected purchase. The strict balance (<c>false</c>) is what the debt
    /// cascade computes its shortfall on.
    /// </summary>
    Task<int> GetBalance(int user_id, bool include_verifying = true);

    /// <summary>Counted balance per user (the <c>include_verifying</c> rule); users without rows are absent.</summary>
    Task<Dictionary<int, int>> GetBalances(IEnumerable<int> user_ids);

    /// <summary>CAS: moves every wallet row of one invoice in a direction from one status to another; returns the affected count.</summary>
    Task<int> SetInvoiceRowsStatus(int invoice_code, BalanceDirection direction, BalanceStatus from, BalanceStatus to);

    /// <summary>CAS: moves the given wallet rows from one status to another; returns the affected count.</summary>
    Task<int> SetRowsStatus(IEnumerable<int> ids, BalanceStatus from, BalanceStatus to);
}
