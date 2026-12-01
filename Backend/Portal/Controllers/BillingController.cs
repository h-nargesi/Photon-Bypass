using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

public class PayRequest
{
    public int Value { get; set; }

    public string? Target { get; set; }
}

public class SettleWalletRequest
{
    public int Code { get; set; }

    public string? Target { get; set; }
}

public class InvoiceCodeRequest
{
    public int Code { get; set; }
}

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
    public async Task<ApiResult> RegisterReceipt([FromForm] int code, [FromForm] string? target, IFormFile? file, [FromForm] string? text)
    {
        await LoadJobContextAsync(target);

        byte[]? image = null;
        string? file_name = null;
        string? content_type = null;

        if (file is { Length: > 0 })
        {
            if (file.Length > 2_097_152)
            {
                throw new UserException("حجم تصویر رسید بیش از حد مجاز است!",
                    $"Receipt file too large: {file.Length}");
            }

            using var stream = file.OpenReadStream();

            using var reader = new MemoryStream();
            await stream.CopyToAsync(reader);

            image = reader.ToArray();
            file_name = file.FileName;
            content_type = file.ContentType;
        }

        var result = await application.RegisterReceipt(code, image, file_name, content_type, text);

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
    public async Task<ApiResult> RejectReceipt([FromBody] InvoiceCodeRequest request)
    {
        await LoadJobContextAsync();

        var result = await receipt_review.Reject(request.Code);

        return SafeApiResult(result);
    }

    private static ReceiptSearchFilter ParseReceiptFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return new ReceiptSearchFilter { Status = BalanceStatus.Verifying };

        if (string.Equals(status.Trim(), ReceiptStatusAll, StringComparison.OrdinalIgnoreCase)) return new ReceiptSearchFilter();

        if (!Enum.TryParse<BalanceStatus>(status, out var value) || !Enum.IsDefined(value))
        {
            throw new UserException("فیلتر وضعیت رسید نامعتبر است!", $"Invalid receipt status filter: {status}");
        }

        return new ReceiptSearchFilter { Status = value };
    }
}
