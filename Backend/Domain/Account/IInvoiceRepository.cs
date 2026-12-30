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
    /// The single-open-invoice rule (Docs/51 D1, Docs/52 D5): issuing a new
    /// invoice cancels that payer's every unpaid open invoice — Pending or a
    /// delivered bill, any kind — in the same transaction. Returns the number
    /// of canceled rows.
    /// </summary>
    Task<int> CancelOpenInvoices(int user_id);

    /// <summary>Whether the payer holds a Verifying invoice with submitted evidence (Docs/52 §4.1).</summary>
    Task<bool> HasVerifyingInvoice(int user_id);

    Task<int> TransitionStatus(int code, InvoiceStatus from, InvoiceStatus to);

    /// <summary>
    /// Submits receipt evidence (Docs/51 §1.1): Pending or a delivered bill
    /// moves to Verifying carrying the declared numeric amount (equal to the
    /// invoice's Payable, enforced by the table's CHECK) and the image XOR
    /// text. Returns 0 when the invoice is not open for evidence.
    /// </summary>
    Task<int> RegisterReceipt(int code, int amount, byte[]? image, string? text);

    /// <summary>
    /// Replaces the evidence of a Verifying receipt in place (Docs/51 §1.1):
    /// no previous image or text is kept, the amount stays. Returns 0 once
    /// the receipt is reviewed.
    /// </summary>
    Task<int> EditReceipt(int code, byte[]? image, string? text);

    /// <summary>
    /// The admin money-document queue (Docs/15 review phase, D8; amended
    /// Docs/51 §1.4): receipt invoices plus Gift rows, oldest first,
    /// server-side paged. The stored image never travels with the rows.
    /// </summary>
    Task<(List<ReceiptRowModel> Rows, int TotalCount)> Search(ReceiptSearchFilter filter, int page, int page_size);

    /// <summary>The stored receipt image of an invoice; null when it has none.</summary>
    Task<byte[]?> GetReceiptImage(int code);
}
