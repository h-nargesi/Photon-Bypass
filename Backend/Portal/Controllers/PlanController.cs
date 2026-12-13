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

    /// <summary>
    /// Docs/46 D2: the one-time re-baseline of the x-ui traffic history behind
    /// the migration cohort — admin-only, dry-run by default. <c>align</c>
    /// additionally re-pins the stacked quota to what x-ui enforces today
    /// (Docs/46 D3, the over-granted migration purchases) — run the dry-run
    /// first and read its report before passing it.
    /// </summary>
    [Authorize(Policy = ServiceFactory.AdminPolicy)]
    [HttpPost("rebaseline-traffic")]
    public async Task<ApiResult> RebaselineTraffic([FromQuery] bool dryRun = true, [FromQuery] bool align = false)
    {
        await LoadJobContextAsync();

        var result = await application.RebaselineTraffic(dryRun, align);

        return SafeApiResult(result);
    }

    /// <summary>Selectable realms for the purchase flow (Docs/22 D4).</summary>
    [HttpGet("realms")]
    public async Task<ApiResult> GetRealms()
    {
        await LoadJobContextAsync();

        var result = await application.GetRealms();

        return SafeApiResult(result);
    }

    /// <summary>
    /// D3 system suggestion for the next VPN username of the acting user, or of the
    /// on-behalf <paramref name="target"/> (Docs/42) — the suggestion bases on the
    /// account owner's prefix, mirroring <see cref="NewAccount"/>.
    /// </summary>
    [HttpGet("suggest-username")]
    public async Task<ApiResult> SuggestUsername([FromQuery] string? target)
    {
        await LoadJobContextAsync(target);

        var result = await application.SuggestUsername(target);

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
    /// Docs/43 D9: syncs the account's usage from its data plane on demand and
    /// answers its plan state; a data plane without the ability answers the
    /// current state untouched.
    /// </summary>
    [HttpPost("refresh-plan-state")]
    public async Task<ApiResult> RefreshPlanState([FromBody] RefreshPlanStateRequest request)
    {
        if (request.AccountId == null)
        {
            return BadRequestApiResult(message: MissingAccountIdMessage);
        }

        await LoadJobContextAsync(request.AccountId);

        var result = await application.RefreshPlanState(request.AccountId.Value);

        return SafeApiResult(result);
    }

    /// <summary>
    /// The purchasable plans of the caller's pricing group (Docs/34 D1): with
    /// an <c>accountId</c> the realm defaults to the account's (a stale re-pick
    /// sends <c>realmId</c>); without one — a first purchase — <c>realmId</c>
    /// is required and <c>target</c> is the on-behalf owner, like
    /// <see cref="NewAccount"/>.
    /// </summary>
    [HttpGet("plans")]
    public async Task<ApiResult> GetPlans([FromQuery] int? accountId, [FromQuery] int? realmId, [FromQuery] string? target)
    {
        if (accountId == null && realmId == null)
        {
            return BadRequestApiResult(message: "انتخاب سرور الزامی است!");
        }

        if (accountId != null)
        {
            await LoadJobContextAsync(accountId);
        }
        else
        {
            await LoadJobContextAsync(target);
        }

        var result = await application.Plans(accountId, realmId, target);

        return SafeApiResult(result);
    }

    /// <summary>
    /// Quotes a purchase (Docs/29), priced like the purchase itself (Docs/34
    /// D3): a renewal prices on the account's realm unless it is stale (then
    /// <c>RealmId</c> re-picks); an account-less request is a first purchase
    /// and needs a realm. Only the axes the plan constrains have to be sent;
    /// the application refuses a missing or out-of-range one with a
    /// user-facing message.
    /// </summary>
    [HttpPost("estimate")]
    public async Task<ApiResult> Estimate([FromBody] RenewalRequest request)
    {
        if (request.AccountId == null && request.RealmId == null)
        {
            return BadRequestApiResult(message: "انتخاب سرور الزامی است!");
        }

        if (request.AccountId != null)
        {
            await LoadJobContextAsync(request.AccountId);
        }
        else
        {
            await LoadJobContextAsync(request.Target);
        }

        var result = await application.Estimate(request.AccountId, request.RealmId, request.Target,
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
