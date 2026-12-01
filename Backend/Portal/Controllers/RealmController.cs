using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

/// <summary>
/// Admin realm create/update (idea 8). The customer purchase list stays
/// <c>GET /api/plan/realms</c>.
/// </summary>
[ApiController]
[Route("/api/[controller]")]
public class RealmController(
    IRealmCrudApplication application,
    IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private readonly IRealmCrudApplication application = application;

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("list")]
    public async Task<ApiResult> GetList()
    {
        await LoadJobContextAsync();

        var result = await application.GetList();

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("save")]
    public async Task<ApiResult> Save([FromBody] SaveRealmModel request)
    {
        await LoadJobContextAsync();

        var result = await application.Save(request);

        return SafeApiResult(result);
    }
}
