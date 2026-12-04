using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Account;

public interface IInvoiceRepository
{
    IDbContext DbContext { get; }

    Task<int> GenerateNewInvoiceCode();

    Task<int> Insert(InvoiceEntity invoice);

    /// <summary>
    /// One invoice by code. Like every ordinary read it keeps the receipt
    /// blob and text out of the row (Docs/15 D8): <see cref="InvoiceEntity.HasReceipt"/>
    /// derives from <c>ReceiptAt</c> and the bytes come from <see cref="GetReceiptImage"/>.
    /// </summary>
    Task<InvoiceEntity?> GetByCode(int code);

    /// <inheritdoc cref="GetByCode" /> — scoped to the invoice owner's username.
    Task<InvoiceEntity?> GetByCodeOwner(string target, int code);

    /// <inheritdoc cref="GetByCode" /> — the owner's pending invoices.
    Task<List<InvoiceEntity>> GetPendingByUser(int user_id);

    /// <summary>
    /// Cancels the user's pending invoices. <paramref name="kind"/> narrows
    /// the sweep: a top-up cancels only pending top-ups, so charging the
    /// wallet never kills a pending purchase (Docs/34 D5); null cancels every
    /// pending invoice — the latest purchase intent wins.
    /// </summary>
    Task<int> CancelPreviousPending(int user_id, InvoiceKind? kind = null);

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
