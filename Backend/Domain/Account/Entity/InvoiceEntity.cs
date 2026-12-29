using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Domain.Account.Entity;

[Table("Invoice")]
public class InvoiceEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Code { get; set; }

    [NotMapped]
    public int Id { get => Code; set => Code = value; }

    /// <summary>Panel user the invoice belongs to (Docs/22 D8: payer = panel user).</summary>
    public int UserId { get; set; }

    /// <summary>VPN account a plan invoice renews (Docs/22 §2); null on wallet-topup invoices.</summary>
    public int? VpnAccountId { get; set; }

    public InvoiceKind Kind { get; set; }

    public string Title { get; set; } = null!;

    public int TotalPrice { get; set; }

    public int WalletDeduction { get; set; }

    public int Payable { get; set; }

    public string? Action { get; set; }

    /// <summary>Quote snapshot (Docs/29). Settlement writes these and does not recompute.</summary>
    public int? PlanId { get; set; }

    public byte? QuoteUsers { get; set; }

    public short? QuoteDays { get; set; }

    public long? QuoteTraffic { get; set; }

    public int? QuoteBandwidth { get; set; }

    /// <summary>Burst twin of <see cref="QuoteBandwidth"/> (Docs/37): null = no burst.</summary>
    public int? QuoteBandwidthBurst { get; set; }

    /// <summary>First-auth twin of the quote snapshot (Docs/39): null = a normal assigned plan.</summary>
    public bool? QuoteStartsOnFirstAuth { get; set; }

    /// <summary>Activation deadline the settlement writes as the initial expiry (Docs/39 D1).</summary>
    public short? QuoteActivationDeadlineDays { get; set; }

    /// <summary>The logged-in user who issued the invoice. Differs from <see cref="UserId"/> when an admin pays for someone.</summary>
    public int? ActorId { get; set; }

    /// <summary>
    /// The invoice lifecycle (Docs/52 §3, Docs/56 D1) — its own enum since the
    /// finance phase; the stored values carry over from the shared-enum era.
    /// </summary>
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Pending;

    /// <summary>
    /// What became of the purchase (Docs/52 §3, Docs/56 D2), independent of
    /// <see cref="Status"/>: a receipt decision changes the payment status,
    /// this records the purchase result. Null = unset (unexecuted purchase,
    /// non-purchase invoice, or a pre-finance invoice).
    /// </summary>
    public PurchaseOutcome? PurchaseOutcome { get; set; }

    /// <summary>
    /// The numeric receipt amount in Toman (Docs/56 D3): equal to
    /// <see cref="Payable"/> when set — written by the Phase 2 submission and
    /// edit paths; historical reviewed receipts keep null.
    /// </summary>
    public int? ReceiptAmount { get; set; }

    public byte[]? ReceiptImage { get; set; }

    public string? ReceiptText { get; set; }

    public DateTime? ReceiptAt { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;

    /// <summary>
    /// Whether a receipt is registered. Derived from <see cref="ReceiptAt"/>:
    /// ordinary invoice reads keep the receipt blob and text out of the row
    /// (Docs/15 D8), so the columns themselves are not a reliable signal —
    /// only <c>GetReceiptImage</c> loads them.
    /// </summary>
    [NotMapped]
    public bool HasReceipt => ReceiptAt != null;
}
