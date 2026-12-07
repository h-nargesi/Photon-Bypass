using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Account;

/// <summary>
/// VPN-account persistence (Docs/22 D1/D2): per-realm VPN identities owned by
/// panel users. The username is globally unique and always starts with the
/// owner's panel username (D3).
/// </summary>
public interface IVpnAccountRepository : IEditableRepository<VpnAccountEntity>
{
    Task<List<VpnAccountEntity>> GetByUser(int user_id);

    /// <summary>
    /// Every account of the given users, any status (Docs/31 D1/D4): the
    /// access area lists Deactivated accounts too, so a revival renewal
    /// reaches its account.
    /// </summary>
    Task<List<VpnAccountEntity>> GetByUsers(IEnumerable<int> user_ids);

    /// <summary>Accounts not Deactivated (portal-visible set, Docs/22 D12).</summary>
    Task<List<VpnAccountEntity>> GetVisibleByUser(int user_id);

    Task<List<VpnAccountEntity>> GetVisibleByUsers(IEnumerable<int> user_ids);

    Task<VpnAccountEntity?> GetAccount(int id);

    Task<VpnAccountEntity?> GetVisibleAccount(int id);

    Task<VpnAccountEntity?> GetAccount(string username);

    /// <summary>Every account id of the given usernames, any status (traffic merge, x-ui collector).</summary>
    Task<Dictionary<string, int>> GetAccountIdByUsername(IEnumerable<string> usernames);

    Task<Dictionary<int, string>> GetUsernamesByAccountId(IEnumerable<int> ids);

    /// <summary>Active accounts keyed by id — the radius-valid set (Docs/22 D12).</summary>
    Task<Dictionary<int, VpnAccountEntity>> GetActiveAccounts(IEnumerable<int> account_ids);

    Task<List<VpnAccountEntity>> GetAll();

    /// <summary>
    /// Whether the realm still has a VPN account the panel provisions
    /// (anything but <see cref="VpnAccountStatus.Deactivated"/>). A server
    /// cannot leave such a realm.
    /// </summary>
    Task<bool> HasManagedAccount(int realm_id);

    /// <summary>
    /// The nested account rows of the management user list (Docs/22 §3.6):
    /// per-account scalars plus the latest plan summary from PlanState.
    /// </summary>
    Task<List<UserAccountOverviewModel>> GetAccountsOverview(IEnumerable<string> panel_usernames);

    /// <summary>
    /// First free candidate for the owner's next VPN username (D3 system
    /// suggestion). The base is the owner's account prefix (Docs/42).
    /// </summary>
    Task<string> SuggestUsername(string base_username);

    Task UpdateWarningTimes(IEnumerable<int> account_ids);

    Task SetStatus(IEnumerable<int> account_ids, VpnAccountStatus status);

    /// <summary>
    /// Conditional status move (Docs/15 review phase): only accounts currently
    /// in <paramref name="from"/> change, which keeps "Blocked replaces only
    /// Active" and "Active only from Blocked" safe against a concurrent
    /// <c>set-account-status</c>. Returns the affected count.
    /// </summary>
    Task<int> SetStatusFrom(IEnumerable<int> account_ids, VpnAccountStatus from, VpnAccountStatus to);
}
