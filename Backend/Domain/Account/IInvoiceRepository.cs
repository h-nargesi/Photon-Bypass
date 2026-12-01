using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Account;

public interface IInvoiceRepository
{
    IDbContext DbContext { get; }

    Task<int> GenerateNewInvoiceCode();

    Task<int> Insert(InvoiceEntity invoice);

    Task<InvoiceEntity?> GetByCode(int code);

    Task<InvoiceEntity?> GetByCodeOwner(string target, int code);

    Task<List<InvoiceEntity>> GetPendingByUser(int user_id);

    Task<int> CancelPreviousPending(int user_id);

    Task<int> TransitionStatus(int code, BalanceStatus from, BalanceStatus to);

    Task<int> RegisterReceipt(int code, byte[]? image, string? text);

    /// <summary>
    /// The admin receipt queue (Docs/15 review phase, D8): receipt invoices
    /// only (<c>ReceiptAt IS NOT NULL</c>), oldest first, server-side paged.
    /// The stored image never travels with the rows.
    /// </summary>
    Task<(List<ReceiptRowModel> Rows, int TotalCount)> Search(ReceiptSearchFilter filter, int page, int page_size);

    /// <summary>The stored receipt image of an invoice; null when it has none.</summary>
    Task<byte[]?> GetReceiptImage(int code);
}
