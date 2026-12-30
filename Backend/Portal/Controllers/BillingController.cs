using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

/// <summary>
/// Customer billing endpoints plus the admin receipt review (Docs/15 review
/// phase): the receipt queue with its image, approve and reject.
/// </summary>
[ApiController]
[Route("/api/[controller]")]
public class BillingController(
    IBillingApplication application, IReceiptReviewApplication receipt_review, IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private const string ReceiptStatusAll = "all";

    private readonly IBillingApplication application = application;

    private readonly IReceiptReviewApplication receipt_review = receipt_review;

    [Authorize]
    [HttpPost("pay")]
    public async Task<ApiResult> Pay([FromBody] PayRequest request)
    {
        await LoadJobContextAsync(request.Target);

        var result = await application.IssueTopUp(request.Value);

        return SafeApiResult(result);
    }

    [Authorize]
    [HttpGet("get-invoice")]
    public async Task<ApiResult> GetInvoice([FromQuery] int code, [FromQuery] string? target)
    {
        await LoadJobContextAsync(target);

        var result = await application.GetInvoice(code);

        return SafeApiResult(result);
    }
    [Authorize]
    [HttpPost("register-receipt")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(3_145_728)]
    public async Task<ApiResult> RegisterReceipt([FromForm] int code, [FromForm] int amount, [FromForm] string? target, IFormFile? file, [FromForm] string? text)
    {
        await LoadJobContextAsync(target);

        var payload = await ReadReceiptFile(file);

        var result = await application.RegisterReceipt(code, amount, payload.Image, payload.FileName, payload.ContentType, text);

        return SafeApiResult(result);
    }

    [Authorize]
    [HttpPost("edit-receipt")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(3_145_728)]
    public async Task<ApiResult> EditReceipt([FromForm] int code, [FromForm] string? target, IFormFile? file, [FromForm] string? text)
    {
        await LoadJobContextAsync(target);

        var payload = await ReadReceiptFile(file);

        var result = await application.EditReceipt(code, payload.Image, payload.FileName, payload.ContentType, text);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Records a bank receipt the user gave the admin (Docs/51 §1.3): the
    /// evidence attaches to the target payer's invoice, which starts approved.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("admin-deposit")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(3_145_728)]
    public async Task<ApiResult> AdminDeposit([FromForm] int amount, [FromForm] string? target, IFormFile? file, [FromForm] string? text)
    {
        await LoadJobContextAsync(target);

        var payload = await ReadReceiptFile(file);

        var result = await application.IssueBankDeposit(amount, payload.Image, payload.FileName, payload.ContentType, text);

        return SafeApiResult(result);
    }

    /// <summary>Records a gift on the target payer (Docs/51 §1.4): ordinary credit without a receipt.</summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("gift")]
    public async Task<ApiResult> Gift([FromBody] GiftRequest request)
    {
        await LoadJobContextAsync(request.Target);

        var result = await application.IssueGift(request.Amount);

        return SafeApiResult(result);
    }

    [Authorize]
    [HttpPost("settle-wallet")]
    public async Task<ApiResult> SettleWallet([FromBody] SettleWalletRequest request)
    {
        await LoadJobContextAsync(request.Target);

        var result = await application.SettleWallet(request.Code);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Admin receipt queue (Docs/15 review phase, D8): <c>status</c> is a
    /// <see cref="BalanceStatus"/> value (default: Verifying — the unreviewed
    /// receipts) or <c>all</c>.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("receipts")]
    public async Task<ApiResult> GetReceipts([FromQuery] string? status, [FromQuery] int page = 1)
    {
        await LoadJobContextAsync();

        var result = await receipt_review.GetReceipts(ParseReceiptFilter(status), page);

        return SafeApiResult(result);
    }

    /// <summary>The stored receipt image, served with its sniffed content type.</summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("receipt-image")]
    public async Task<IActionResult> GetReceiptImage([FromQuery] int code)
    {
        await LoadJobContextAsync();

        var (bytes, content_type) = await receipt_review.GetReceiptImage(code);

        return File(bytes, content_type);
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("approve-receipt")]
    public async Task<ApiResult> ApproveReceipt([FromBody] InvoiceCodeRequest request)
    {
        await LoadJobContextAsync();

        var result = await receipt_review.Approve(request.Code);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("reject-receipt")]
    public async Task<ApiResult> RejectReceipt([FromBody] RejectReceiptRequest request)
    {
        await LoadJobContextAsync();

        var result = await receipt_review.Reject(request.Code, request.Reason ?? string.Empty);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Rejects a previously approved credit (Docs/51 §1.5): the credit leaves
    /// the counted balance and the debt cascade follows.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("reject-approved")]
    public async Task<ApiResult> RejectApproved([FromBody] RejectReceiptRequest request)
    {
        await LoadJobContextAsync();

        var result = await receipt_review.RejectApproved(request.Code, request.Reason ?? string.Empty);

        return SafeApiResult(result);
    }

    /// <summary>Reads the optional receipt image with its client hints (the shared shape of the register/edit endpoints).</summary>
    private static async Task<(byte[]? Image, string? FileName, string? ContentType)> ReadReceiptFile(IFormFile? file)
    {
        if (file is not { Length: > 0 })
        {
            return (null, null, null);
        }

        if (file.Length > 2_097_152)
        {
            throw new UserException("حجم تصویر رسید بیش از حد مجاز است!",
                $"Receipt file too large: {file.Length}");
        }

        using var stream = file.OpenReadStream();

        using var reader = new MemoryStream();

        await stream.CopyToAsync(reader);

        return (reader.ToArray(), file.FileName, file.ContentType);
    }

    private static ReceiptSearchFilter ParseReceiptFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return new ReceiptSearchFilter { Status = InvoiceStatus.Verifying };

        if (string.Equals(status.Trim(), ReceiptStatusAll, StringComparison.OrdinalIgnoreCase)) return new ReceiptSearchFilter();

        if (!Enum.TryParse<InvoiceStatus>(status, out var value) || !Enum.IsDefined(value))
        {
            throw new UserException("فیلتر وضعیت رسید نامعتبر است!", $"Invalid receipt status filter: {status}");
        }

        return new ReceiptSearchFilter { Status = value };
    }
}
