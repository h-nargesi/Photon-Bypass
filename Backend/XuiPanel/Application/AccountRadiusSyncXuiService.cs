using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Xui.WebService;

namespace PhotonBypass.Xui.Application;

public class AccountRadiusSyncXuiService(
    Lazy<IXuiApi> api,
    Lazy<IRenewalRepository> renewal_repo,
    Lazy<IDataPlaneBindingRepository> binding_repo) : IInfraAccountRadiusSyncService
{
    private Lazy<IXuiApi> Api { get; } = api;
    private Lazy<IRenewalRepository> RenewalRepo { get; } = renewal_repo;
    private Lazy<IDataPlaneBindingRepository> BindingRepo { get; } = binding_repo;

    public async Task RemoveUsers(ServerEntity radius, IEnumerable<string> usernames)
    {
        var target_set = ToTargetSet(usernames);

        if (target_set.Count == 0) return;

        var clients = await Api.Value.ListClients(radius);

        foreach (var client in clients.Where(client => target_set.Contains(client.Email)))
        {
            await Api.Value.RemoveClient(radius, client.Uuid);
        }
    }

    public Task DeactivateUser(ServerEntity radius, IEnumerable<string> usernames)
    {
        return DisableClients(radius, usernames);
    }

    public Task<List<string>> SweepDeactivateUsers(ServerEntity radius, HashSet<string> usernames)
    {
        return DisableClients(radius, usernames);
    }

    public async Task ActivateUser(ServerEntity radius, IEnumerable<string> usernames)
    {
        var target_set = ToTargetSet(usernames);

        if (target_set.Count == 0)
        {
            return;
        }

        foreach (var client in (await Api.Value.ListClients(radius))
                     .Where(client => target_set.Contains(client.Email) && !client.Enable))
        {
            client.Enable = true;

            await Api.Value.UpdateClient(radius, client.Uuid, client);
        }
    }

    public async Task SyncUserAndActive(ServerEntity radius, VpnAccountEntity account, RenewalEntity renewal)
    {
        // Docs/39 D9 (IDEAS 7): the x-ui data plane has no first-auth semantics —
        // the issue-time guard keeps such plans off x-ui realms, and this throw
        // is the last line of defense for one that slipped through
        if (renewal.FirstAuth)
        {
            throw new UserException("پلن «شروع با اولین اتصال» روی سرورهای x-ui پشتیبانی نمی‌شود!",
                $"The x-ui adapter refuses a first-auth renewal (Docs/39 D9): server={radius.Name}, user={account.Username}, renewal={renewal.Id}");
        }

        var uuid = string.IsNullOrEmpty(account.VpnPassword)
            ? Guid.NewGuid().ToString()
            : account.VpnPassword;

        var client = await Api.Value.GetClient(radius, account.Username);

        if (client == null)
        {
            await Api.Value.AddClient(radius, XuiEncoding.BuildClient(account.Username, uuid, renewal));
        }
        else
        {
            // Key by the UUID currently live in the panel: statistics are keyed
            // by email, so the update preserves up/down counters even when the
            // UUID drifts from the database (Docs/17 D13 UUID-rotation branch).
            // Docs/46 D5: the live client's subscription fields travel with the
            // update — x-ui replaces the stored client with the payload's
            // object, so the built client echoes them or they are wiped.
            await Api.Value.UpdateClient(radius, client.Uuid, XuiEncoding.BuildClient(account.Username, uuid, renewal, client));
        }

        await Api.Value.ResetClientTraffic(radius, account.Username);

        // Docs/17 D6 + Docs/50 phase 6: the counter resets with the push, so the
        // anchor re-bases on the account's data-plane binding (never the renewal):
        // the first poll after this charges the counter from zero
        var binding = await BindingRepo.Value.GetByAccount(account.Id) ??
                      new DataPlaneBindingEntity { AccountId = account.Id };

        binding.ServerId = radius.Id;
        binding.CounterAnchor = null;
        binding.LastPollAt = null;
        binding.UpdatedAt = DateTime.Now;

        await BindingRepo.Value.Save(binding);

        if (renewal.Id > 0)
        {
            // the renewal keeps only the usage truth; its pre-phase anchor
            // columns are cleared so the transitional fallback never wins
            renewal.LastSeenCounter = null;
            renewal.LastPollTime = null;

            await RenewalRepo.Value.Save(renewal);
        }
    }

    public async Task<string> ChangeVpnPassword(ServerEntity radius, string username, string uuid)
    {
        var client = await Api.Value.GetClient(radius, username)
                  ?? throw new UserException(
                         "شناسه‌ی اتصال شما روی سرور یافت نشد؛ لطفاً با پشتیبانی تماس بگیرید.",
                         $"The x-ui client is missing for credential rotation: (server={radius.Name}, user={username})");

        // Rotation is a patch-only UUID swap (Docs/16 D4): the update is keyed by
        // the UUID currently live in the panel (statistics are email-keyed and
        // survive the change), quota/expiry/enable pass through untouched and no
        // traffic reset or renewal-anchor rewrite may happen here.
        var live_uuid = client.Uuid;

        client.Uuid = uuid;

        await Api.Value.UpdateClient(radius, live_uuid, client);

        return uuid;
    }

    // one full listing for the whole batch: a per-username GetClient costs
    // a complete inbound fetch each time, and the hourly sweeps call this
    // with many users at once
    private async Task<List<string>> DisableClients(ServerEntity radius, IEnumerable<string> usernames)
    {
        var target_set = ToTargetSet(usernames);

        if (target_set.Count == 0)
        {
            return [];
        }

        var disabled = new List<string>();

        foreach (var client in (await Api.Value.ListClients(radius))
                     .Where(client => target_set.Contains(client.Email) && client.Enable))
        {
            client.Enable = false;

            await Api.Value.UpdateClient(radius, client.Uuid, client);

            disabled.Add(client.Email);
        }

        return disabled;
    }

    private static HashSet<string> ToTargetSet(IEnumerable<string> usernames)
    {
        return usernames.Where(username => !string.IsNullOrEmpty(username)).ToHashSet();
    }
}
