using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

/// <summary>
/// Admin pricing-plan catalog (Docs/33). The customer purchase list stays
/// <c>GET /api/plan/realms</c> and the quote flow of <c>PlanController</c>.
/// </summary>
[ApiController]
[Route("/api/pricing-plan")]
public class PricingPlanController(
    IPricingPlanApplication application,
    IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private readonly IPricingPlanApplication application = application;

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("list")]
    public async Task<ApiResult> GetList()
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.GetList());
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("save")]
    public async Task<ApiResult> Save([FromBody] SavePricingPlanModel request)
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.Save(request));
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("delete")]
    public async Task<ApiResult> Delete([FromBody] DeletePricingPlanRequest request)
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.Delete(request.Id ?? 0));
    }

    /// <summary>
    /// The calculator tester of the plan editor (Docs/33 D10): the draft
    /// script of the textarea runs uncached with the admin's input.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("test")]
    public async Task<ApiResult> Test([FromBody] TestPricingPlanModel request)
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.Test(request));
    }
}
