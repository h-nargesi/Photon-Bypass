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

/// <summary>Admin user-group catalog (Docs/28). Hidden from managers and users.</summary>
[ApiController]
[Route("/api/user-group")]
public class UserGroupController(
    IUserGroupApplication application,
    IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private readonly IUserGroupApplication application = application;

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("list")]
    public async Task<ApiResult> GetList()
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.GetList());
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("save")]
    public async Task<ApiResult> Save([FromBody] SaveUserGroupModel request)
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.Save(request));
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("delete")]
    public async Task<ApiResult> Delete([FromBody] DeleteUserGroupRequest request)
    {
        await LoadJobContextAsync();

        return SafeApiResult(await application.Delete(request.Id ?? 0));
    }
}
