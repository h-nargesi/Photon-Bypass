using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;

namespace PhotonBypass.Infra.Radius;

public interface IInfraAccountRadiusSyncService
{
    Task RemoveUsers(ServerEntity radius, IEnumerable<string> usernames);

    Task<List<string>> SweepDeactivateUsers(ServerEntity radius, HashSet<string> usernames);

    Task DeactivateUser(ServerEntity radius, IEnumerable<string> usernames);

    Task ActivateUser(ServerEntity radius, IEnumerable<string> usernames);

    Task SyncUserAndActive(ServerEntity radius, VpnAccountEntity account, RenewalEntity renewal);

    /// <summary>
    /// Docs/50 D8 (2026-12-26): retires an ended grant on the data plane. User Manager removes
    /// the grant's assignment unless a kept grant still needs the same profile; x-ui holds one
    /// client state and needs nothing here (the next push or the disable covers it).
    /// </summary>
    Task RetireGrant(ServerEntity radius, VpnAccountEntity account, RenewalEntity ended, IReadOnlyCollection<RenewalEntity> keep);

    /// <summary>
    /// Applies the credential and returns the effective value: Radius adapters
    /// echo the password they applied; the x-ui adapter applies the UUID passed
    /// in (generated once per request by the dispatcher, Docs/16 D4).
    /// </summary>
    Task<string> ChangeVpnPassword(ServerEntity radius, string username, string password);
}