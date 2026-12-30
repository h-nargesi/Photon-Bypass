using PhotonBypass.Application.Billing.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Result;

namespace PhotonBypass.Application.Billing;

public interface IBillingApplication
{
    Task<ApiResult<int?>> IssueTopUp(int value);

    /// <summary>
    /// Issues a plan invoice; <paramref name="vpn_account_id"/> anchors it to
    /// the renewed account (Docs/22 §2), null on new-account invoices that
    /// only resolve at settlement.
    /// </summary>
    Task<ApiResult<int?>> IssuePlanInvoice(int estimate, string action, string title, int? vpn_account_id = null, PlanQuote? quote = null, int? actor_id = null);

    Task<ApiResult<InvoiceModel?>> GetInvoice(int code);

    /// <summary>
    /// Submits receipt evidence (Docs/51 §1.1): the declared numeric
    /// <paramref name="amount"/> must equal the invoice's Payable; the image
    /// XOR text travels with it. A Pending invoice or a delivered bill moves
    /// to Verifying with zero money effect.
    /// </summary>
    Task<ApiResult> RegisterReceipt(int code, int amount, byte[]? image, string? file_name, string? content_type, string? text);

    /// <summary>
    /// Replaces the evidence of the user's Verifying receipt in place
    /// (Docs/51 §1.1): the amount stays, the previous image or text is not
    /// kept, and no History row is written. Refused once reviewed.
    /// </summary>
    Task<ApiResult> EditReceipt(int code, byte[]? image, string? file_name, string? content_type, string? text);

    /// <summary>
    /// Records a bank receipt the user gave the admin (Docs/51 §1.3,
    /// Docs/53 §2.4): the evidence attaches to a new invoice of the target
    /// payer that starts <see cref="InvoiceStatus.Completed"/> — the credit
    /// counts at once, never the review queue, and the single-open-invoice
    /// lock does not apply.
    /// </summary>
    Task<ApiResult> IssueBankDeposit(int amount, byte[]? image, string? file_name, string? content_type, string? text);

    /// <summary>
    /// Records a gift (Docs/51 §1.4, Docs/53 §2.5): ordinary credit on the
    /// target payer, no receipt, starts <see cref="InvoiceStatus.Completed"/>
    /// and is rejectable later like any approved credit.
    /// </summary>
    Task<ApiResult> IssueGift(int amount);

    Task<ApiResult> SettleWallet(int code);
}
