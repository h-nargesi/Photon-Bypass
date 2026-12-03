using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

[Authorize]
[ApiController]
[Route("/api/[controller]")]
public class PlanController(
    IPlanApplication application, IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private readonly IPlanApplication application = application;

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("renewals")]
    public async Task<ApiResult> Renewals(string? username, string? sort)
    {
        await LoadJobContextAsync();
        return SafeApiResult(await application.Renewals(username, sort));
    }

    /// <summary>Selectable realms for the purchase flow (Docs/22 D4).</summary>
    [HttpGet("realms")]
    public async Task<ApiResult> GetRealms()
    {
        await LoadJobContextAsync();

        var result = await application.GetRealms();

        return SafeApiResult(result);
    }

    /// <summary>D3 system suggestion for the next VPN username of the acting user.</summary>
    [HttpGet("suggest-username")]
    public async Task<ApiResult> SuggestUsername()
    {
        await LoadJobContextAsync();

        var result = await application.SuggestUsername();

        return SafeApiResult(result);
    }

    [HttpGet("plan-state")]
    public async Task<ApiResult> GetPlanState([FromQuery] int? accountId)
    {
        if (accountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(accountId);

        var result = await application.GetPlanState(accountId!.Value);

        return SafeApiResult(result);
    }

    [HttpGet("plan-info")]
    public async Task<ApiResult> GetPlanInfo([FromQuery] int? accountId)
    {
        if (accountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(accountId);

        var result = await application.GetPlanInfo(accountId!.Value);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Quotes a purchase (Docs/29). The plan decides which axes the client
    /// must send; a missing or out-of-range one is refused by the application
    /// with a user-facing message, so nothing is pre-checked here.
    /// </summary>
    [HttpPost("estimate")]
    public async Task<ApiResult> Estimate([FromBody] RenewalRequest request)
    {
        if (request.AccountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(request.AccountId);

        var result = await application.Estimate(request.AccountId.Value,
            request.SimultaneousUserCount, request.Days, request.Gigabytes, request.Bandwidth, request.PlanId);

        return SafeApiResult(result);
    }

    /// <summary>Renewal of an existing VPN account (Docs/22 D5); the axes follow the plan as in <see cref="Estimate"/>.</summary>
    [HttpPost("renewal")]
    public async Task<ApiResult> Renewal([FromBody] RenewalRequest request)
    {
        if (request.AccountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(request.AccountId);

        var result = await application.Renewal(request.AccountId.Value,
            request.SimultaneousUserCount, request.Days, request.Gigabytes, request.RealmId, request.Bandwidth, request.PlanId);

        return SafeApiResult(result);
    }

    /// <summary>
    /// First purchase (Docs/22 D9): realm + VPN username + plan, settled
    /// through the same invoice flow as renewals. The on-behalf owner goes
    /// through the user-level access check, like every financial target.
    /// </summary>
    [HttpPost("new-account")]
    public async Task<ApiResult> NewAccount([FromBody] NewAccountRequest request)
    {
        await LoadJobContextAsync(request.Target);

        if (!request.RealmId.HasValue)
        {
            return BadRequestApiResult(message: "انتخاب سرور الزامی است!");
        }

        var result = await application.NewAccount(request.Username, request.RealmId.Value,
            request.SimultaneousUserCount, request.Days, request.Gigabytes, request.Target, request.Bandwidth, request.PlanId);

        return SafeApiResult(result);
    }
}
