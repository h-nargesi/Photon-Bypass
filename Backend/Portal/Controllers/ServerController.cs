using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Portal;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Result;

namespace PhotonBypass.Portal.Controllers;

public class ServerSetActiveRequest
{
    public int Id { get; set; }

    public bool Active { get; set; }
}

/// <summary>
/// Admin server CRUD (Docs/20 phase 5, D8). The list never carries the stored
/// config — only a has-config flag and the transport. The config modal reads
/// a masked copy (<c>config</c>: secrets replaced by a sentinel, the private
/// key omitted, never cached) and writes a merge on it (<c>set-config</c>);
/// the SSH private key travels only through <c>set-ssh-key</c> or the
/// <c>sshKey</c> field beside a config, never inside it (D5).
/// </summary>
[ApiController]
[Route("/api/[controller]")]
public class ServerController(
    IServerCrudApplication application, IServerConnectionTester connection_tester,
    IJobContext job, Lazy<IAccessService> access) :
    ResultHandlerController(job, access)
{
    private const string MissingServerIdMessage = "شناسه سرور ارسال نشده است!";

    private readonly IServerCrudApplication application = application;

    private readonly IServerConnectionTester connection_tester = connection_tester;

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("list")]
    public async Task<ApiResult> GetList()
    {
        await LoadJobContextAsync();

        var result = await application.GetList();

        return SafeApiResult(result);
    }

    /// <summary>
    /// The masked config of one row (Docs/20 D2–D3). A secret never leaves the
    /// server: the answer carries the mask sentinel in its place and no
    /// private key, and is never cached.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpGet("config")]
    [ResponseCache(NoStore = true)]
    public async Task<ApiResult> Config([FromQuery] int? id)
    {
        if (id == null)
        {
            return BadRequestApiResult(message: MissingServerIdMessage);
        }

        await LoadJobContextAsync();

        return SafeApiResult(await application.GetConfig(id.Value));
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("create")]
    public async Task<ApiResult> Create([FromBody] SaveServerModel request)
    {
        await LoadJobContextAsync();

        var result = await application.Create(request);

        return SafeApiResult(result);
    }

    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("update")]
    public async Task<ApiResult> Update([FromBody] SaveServerModel request)
    {
        await LoadJobContextAsync();

        var result = await application.Update(request);

        return SafeApiResult(result);
    }

    /// <summary>Replaces the config of a row: an untouched mask keeps the stored secret, the stored private key is kept (D3).</summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-config")]
    public async Task<ApiResult> SetConfig([FromBody] SetServerConfigModel request)
    {
        await LoadJobContextAsync();

        var result = await application.SetConfig(request);

        return SafeApiResult(result);
    }

    /// <summary>Stores (or, with a blank, removes) the private key of a row — the key's only channel beside the create/update <c>sshKey</c> field (D5).</summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-ssh-key")]
    public async Task<ApiResult> SetSshKey([FromBody] SetServerSshKeyModel request)
    {
        await LoadJobContextAsync();

        var result = await application.SetSshKey(request);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Activate/deactivate — two-way lifecycle toggle (D8 "full CRUD"; the
    /// one-way `deactivate` of the original step list had no reactivation
    /// path, same recorded deviation as the phase-4 user toggle).
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("set-active")]
    public async Task<ApiResult> SetActive([FromBody] ServerSetActiveRequest request)
    {
        await LoadJobContextAsync();

        var result = await application.SetActive(request.Id, request.Active);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Connection test (Docs/25 D8–D9): the unsaved form when a config is
    /// sent, otherwise the stored configuration of the given id — a body of
    /// <c>{ "id": n }</c> is enough. A mask in the form keeps the stored
    /// secret and an uploaded key goes in <c>sshKey</c> (Docs/20 D3, D5).
    /// Nothing is saved.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("test-connection")]
    public async Task<ApiResult<ServerConnectionReport>> TestConnection([FromBody] TestServerConnectionModel request)
    {
        await LoadJobContextAsync();

        var result = await connection_tester.TestAsync(request);

        return SafeApiResult(ApiResult<ServerConnectionReport>.Success(result));
    }
}
