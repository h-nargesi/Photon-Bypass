using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Application.Connection;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

[Authorize]
[ApiController]
[Route("/api/[controller]")]
public class ConnectionController(
    IConnectionApplication application, IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    [HttpGet("current-con-state")]
    public async Task<ApiResult> GetCurrentConnectionState([FromQuery] int? accountId)
    {
        if (accountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(accountId);

        var result = await application.GetCurrentConnectionState(accountId.Value);

        return SafeApiResult(result);
    }

    [HttpPost("close-con")]
    public async Task<ApiResult> CloseConnection([FromBody] CloseConnectionRequest request)
    {
        if (request.AccountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(request.AccountId);

        if (string.IsNullOrWhiteSpace(request.Server))
        {
            return BadRequestApiResult(message: "سرور خالی است!");
        }

        if (string.IsNullOrWhiteSpace(request.SessionId))
        {
            return BadRequestApiResult(message: "کد اتصال خالی است!");
        }

        var result = await application.CloseConnection(request.Server, request.AccountId!.Value, request.SessionId);

        return SafeApiResult(result);
    }
}
