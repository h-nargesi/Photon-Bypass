using PhotonBypass.Application.Account.Model;
using PhotonBypass.Application.Model;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Result;

namespace PhotonBypass.Application.Account;

/// <summary>
/// Manager/admin user management (Docs/20 phase 4, access matrix §3). All
/// actor→target relationships are validated live against the database — the
/// login-time target-area cache never gates these endpoints, so a freshly
/// created/attached subordinate is manageable within the same session.
/// </summary>
public interface IUserManagementApplication
{
    Task<ApiResult<PagedResult<UserRowModel>>> GetList(string? search, int page);

    /// <summary>Creates a panel user only (Docs/22 D9): the VPN account arrives with the first purchase.</summary>
    Task<ApiResult> Create(CreateUserModel model);

    Task<ApiResult> SetPassword(string target, string password);

    /// <summary>
    /// Docs/40: sets the target's ladder value (replaces set-role +
    /// set-self-service). Admin: anyone but itself, never to Admin; manager:
    /// promoting own dependents to Customer/AccountCreator only — the
    /// promotion detaches them from the manager.
    /// </summary>
    Task<ApiResult> SetType(string target, PanelUserType type);

    /// <summary>Attach (<paramref name="owner"/> set) or detach (null) the target's owner — a Dependent target only (Docs/40 D2). Does not move the group (Docs/28).</summary>
    Task<ApiResult> SetOwner(string target, string? owner);

    /// <summary>
    /// Docs/42: sets (or clears with null) the target's account prefix — the
    /// namespace root of its future VPN usernames. Admin-only; clearing
    /// freezes new-account creation for the target without touching its
    /// type. Existing VPN account names never change.
    /// </summary>
    Task<ApiResult> SetPrefix(string target, string? prefix);

    /// <summary>
    /// Sets (or clears with null) the target's personal threshold override
    /// (Docs/51 §4): a set value wins over the group floor. Admin-only, the
    /// value ≤ 0; the hourly blocking sweep applies the change.
    /// </summary>
    Task<ApiResult> SetPersonalThreshold(string target, int? threshold);

    /// <summary>Moves one non-admin user to a group. Admin only (Docs/28).</summary>
    Task<ApiResult> SetGroup(string target, int group_id);

    /// <summary>
    /// Panel-level status change (Docs/22 D12): Active = portal reachable,
    /// Deactivated = login blocked. The radius sync covers every VPN account
    /// of the user and is best-effort — the hourly sweep reconciles.
    /// </summary>
    Task<ApiResult> SetStatus(string target, PanelUserStatus status);

    /// <summary>
    /// VPN-level status change (Docs/22 D12): per-account suspension and
    /// activation/deactivation. Deactivated is the terminal abandonment
    /// state; the immediate radius sync is best-effort.
    /// </summary>
    Task<ApiResult> SetAccountStatus(int account_id, VpnAccountStatus status);
}
