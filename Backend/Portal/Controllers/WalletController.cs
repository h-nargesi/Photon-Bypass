using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Billing;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Portal;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

[ApiController]
[Route("/api/[controller]")]
public class WalletController(
    IWalletApplication application, IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private readonly IWalletApplication application = application;

    /// <summary>
    /// Wallet history of the target: the owner itself (independent accounts) or
    /// the admin — managers have no access to subordinate wallets (Docs/20 §3).
    /// The money moves through the invoice-backed postings (Docs/51 §1.2–§1.5).
    /// </summary>
    [Authorize]
    [HttpGet("history")]
    public async Task<ApiResult> GetHistory([FromQuery] string? target, [FromQuery] int page = 1)
    {
        await LoadJobContextAsync(target);

        var result = await application.GetHistory(page);

        return SafeApiResult(result);
    }
}
