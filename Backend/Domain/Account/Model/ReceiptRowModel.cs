using System.Text.Json.Serialization;
using PhotonBypass.Tools;

namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// Filter of the admin receipt queue (Docs/15 review phase, D8): a null
/// <see cref="Status"/> lists every receipt regardless of its review state.
/// </summary>
public class ReceiptSearchFilter
{
    public BalanceStatus? Status { get; set; }
}

/// <summary>
/// One row of the admin receipt queue (Docs/15 review phase, D8): a receipt
/// invoice — <c>ReceiptAt IS NOT NULL</c> — with its payer. The receipt image
/// itself never travels with the row (<see cref="HasImage"/> only); it is
/// fetched through <c>GetReceiptImage</c>.
/// </summary>
public class ReceiptRowModel
{
    public int Code { get; set; }

    public int UserId { get; set; }

    public string Username { get; set; } = null!;

    public string? Fullname { get; set; }

    public InvoiceKind Kind { get; set; }

    public string Title { get; set; } = null!;

    public int TotalPrice { get; set; }

    public int WalletDeduction { get; set; }

    /// <summary>Amount the receipt claims — the registered credit row.</summary>
    public int Payable { get; set; }

    public BalanceStatus Status { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime? ReceiptAt { get; set; }

    /// <summary>Jalali display text of <see cref="ReceiptAt"/> — filled by the application.</summary>
    public string? ReceiptAtTitle { get; set; }

    public bool HasImage { get; set; }

    public string? ReceiptText { get; set; }

    /// <summary>
    /// The receipt was registered but the plan purchase was never delivered
    /// (the renewal after the receipt failed): recovery is a new invoice, an
    /// approval never re-runs it.
    /// </summary>
    public bool PlanNotDelivered { get; set; }

    /// <summary>Counted balance of the payer — filled by the application, not by the queue query.</summary>
    public int Balance { get; set; }
}
