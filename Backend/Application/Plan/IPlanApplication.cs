using PhotonBypass.Application.Plan.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Result;

namespace PhotonBypass.Application.Plan;

public interface IPlanApplication
{
    /// <summary>Selectable realms for the purchase flow (Docs/22 D4).</summary>
    Task<ApiResult<List<RealmChoiceModel>>> GetRealms();

    /// <summary>
    /// D3 system suggestion for the next VPN username. Without a <paramref name="target"/>
    /// the suggestion bases on the acting user's own prefix; with one it bases on the
    /// on-behalf owner's prefix, mirroring <see cref="NewAccount"/> exactly (Docs/42 D2).
    /// </summary>
    Task<ApiResult<string>> SuggestUsername(string? target = null);

    Task<ApiResult<PlanStateModel>> GetPlanState(int account_id);

    /// <summary>Docs/43 D9: on-demand usage sync of the account, then its plan state.</summary>
    Task<ApiResult<PlanStateModel>> RefreshPlanState(int account_id);

    Task<ApiResult<PlanInfoModel>> GetPlanInfo(int account_id);

    /// <summary>
    /// The purchasable plans of the caller's pricing group (Docs/34 D1).
    /// With an account the realm defaults to the account's (a stale re-pick
    /// sends its own); without one — a first purchase — the realm decides
    /// alone and <paramref name="target"/> is the on-behalf owner.
    /// </summary>
    Task<ApiResult<List<PlanChoiceModel>>> Plans(int? account_id, int? realm_id, string? target = null);

    /// <summary>
    /// Quotes a purchase (Docs/29), priced exactly like the purchase itself
    /// (Docs/34 D3): the live plan state feeds the calculator, and a realm
    /// only counts while the account is stale — otherwise the account's own
    /// realm prices the quote. Without an account (a first purchase) the
    /// realm decides alone and <paramref name="target"/> is the on-behalf
    /// owner. Only an axis the chosen plan constrains has to be sent; a
    /// missing or out-of-range one is refused with a user-facing message.
    /// <paramref name="plan_id"/> null means the pricing group must offer
    /// exactly one plan.
    /// </summary>
    Task<ApiResult<EstimateResult>> Estimate(int? account_id, int? realm_id = null, string? target = null, byte? users = null,
        short? days = null, int? gigabytes = null, int? bandwidth = null, int? plan_id = null);

    /// <summary>
    /// Renewal of an existing VPN account (Docs/22 D5): stacks on the same
    /// realm/username. <paramref name="realm_id"/> is mandatory when the
    /// account is stale (D6) and re-runs the realm migration.
    /// </summary>
    Task<ApiResult<RenewalResult>> Renewal(int account_id, byte? users, short? days, int? gigabytes, int? realm_id,
        int? bandwidth = null, int? plan_id = null);

    /// <summary>
    /// First purchase (Docs/22 D9): issues the invoice whose settlement creates
    /// the VPN account and its first renewal in one transaction. No VPN account
    /// exists without a plan. <paramref name="target"/> is the on-behalf owner
    /// (Docs/20) — null buys for the acting user.
    /// </summary>
    Task<ApiResult<RenewalResult>> NewAccount(string? username, int realm_id, byte? users, short? days, int? gigabytes,
        string? target = null, int? bandwidth = null, int? plan_id = null);

    /// <summary>
    /// Settlement entry (wallet/receipt): the invoice action routes to the
    /// new-account branch (<c>n</c> token) or to the renewal of the VPN
    /// username it carries. The limits come from the invoice quote
    /// (<see cref="PurchaseLimits"/>) — the invoice is mandatory: settlement
    /// never re-quotes.
    /// </summary>
    Task<ApiResult<RenewalResult>> SettlePurchase(int payer_user_id, int? payment_id, string action, int invoice_code);

    /// <summary>Renewal report for administrators: newest first, at most 200 rows.</summary>
    Task<ApiResult<List<RenewalReportRow>>> Renewals(string? username, string? sort);

    /// <summary>
    /// Docs/46 D2: the one-time re-baseline of the x-ui traffic history behind
    /// the migration cohort — admin-only, <paramref name="dry_run"/> on by
    /// default; <paramref name="align"/> additionally re-pins the stacked quota
    /// to what x-ui enforces (Docs/46 D3, the over-granted purchases).
    /// </summary>
    Task<ApiResult<List<XuiTrafficRebaselineRow>>> RebaselineTraffic(bool dry_run = true, bool align = false);
}
