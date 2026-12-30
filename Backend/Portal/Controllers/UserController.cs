using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Account.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Portal;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

/// <summary>
/// Manager/admin user management (Docs/20 phase 4). Note: these endpoints
/// never route <c>target</c> through <see cref="ResultHandlerController.LoadJobContextAsync(string?)"/>'s
/// cached access check — the application validates the actor→target
/// relationship live against the database, so freshly created or attached
/// subordinates are manageable in the same session.
/// </summary>
[ApiController]
[Route("/api/[controller]")]
public class UserController(
    IUserManagementApplication application, IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private readonly IUserManagementApplication application = application;

    /// <summary>Paged user list — manager sees own subordinates, admin sees everyone.</summary>
    [Authorize(Policy = ServiceFactory.ManagerPolicy)]
    [HttpGet("list")]
    public async Task<ApiResult> GetList([FromQuery] string? search, [FromQuery] int page = 1)
    {
        await LoadJobContextAsync();

        var result = await application.GetList(search, page);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.ManagerPolicy)]
    [HttpPost("create")]
    public async Task<ApiResult> Create([FromBody] CreateUserModel request)
    {
        await LoadJobContextAsync();

        var result = await application.Create(request);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.ManagerPolicy)]
    [HttpPost("set-password")]
    public async Task<ApiResult> SetPassword([FromBody] SetPasswordRequest request)
    {
        await LoadJobContextAsync();

        var result = await application.SetPassword(request.Target!, request.Password!);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.ManagerPolicy)]
    [HttpPost("set-type")]
    public async Task<ApiResult> SetType([FromBody] SetTypeRequest request)
    {
        await LoadJobContextAsync();

        if (request.Type is not { } type)
        {
            throw new UserException("نوع کاربر مشخص نشده!", "set-type requires a Type value.");
        }

        var result = await application.SetType(request.Target!, type);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-owner")]
    public async Task<ApiResult> SetOwner([FromBody] SetOwnerRequest request)
    {
        await LoadJobContextAsync();

        var result = await application.SetOwner(request.Target!, request.Owner);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Sets (or clears) the target's account prefix — the namespace root of
    /// its future VPN usernames (Docs/42). Admin-only; a cleared prefix
    /// freezes new-account creation for the target.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-prefix")]
    public async Task<ApiResult> SetPrefix([FromBody] SetPrefixRequest request)
    {
        await LoadJobContextAsync();

        var result = await application.SetPrefix(request.Target!, request.Prefix);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-group")]
    public async Task<ApiResult> SetGroup([FromBody] SetGroupRequest request)
    {
        await LoadJobContextAsync();

        var result = await application.SetGroup(request.Target!, request.GroupId ?? 0);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Sets (or clears) the target's personal threshold override (Docs/51
    /// §4): a set value wins over the group floor, a cleared one falls back
    /// to it. The hourly blocking sweep applies the change.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-personal-threshold")]
    public async Task<ApiResult> SetPersonalThreshold([FromBody] SetPersonalThresholdRequest request)
    {
        await LoadJobContextAsync();

        var result = await application.SetPersonalThreshold(request.Target!, request.Threshold);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Panel-level status change (Docs/22 D12): Manager may deactivate its own
    /// subordinates; the immediate radius sync of every VPN account is best-effort.
    /// </summary>
    [Authorize(Policy = ServiceFactory.ManagerPolicy)]
    [HttpPost("set-status")]
    public async Task<ApiResult> SetStatus([FromBody] SetStatusRequest request)
    {
        await LoadJobContextAsync();

        if (request.Status is not { } status)
        {
            throw new UserException("وضعیت کاربر مشخص نشده!", "set-status requires a Status value.");
        }

        var result = await application.SetStatus(request.Target!, status);

        return SafeApiResult(result);
    }

    /// <summary>
    /// VPN-level status change (Docs/22 D12): per-account suspension and
    /// activation, independent of the owner's portal status.
    /// </summary>
    [Authorize(Policy = ServiceFactory.ManagerPolicy)]
    [HttpPost("set-account-status")]
    public async Task<ApiResult> SetAccountStatus([FromBody] SetAccountStatusRequest request)
    {
        await LoadJobContextAsync();

        if (request.AccountId is not { } account_id || request.Status is not { } status)
        {
            throw new UserException("اکانت یا وضعیت مشخص نشده!", "set-account-status requires AccountId and Status values.");
        }

        var result = await application.SetAccountStatus(account_id, status);

        return SafeApiResult(result);
    }
}
