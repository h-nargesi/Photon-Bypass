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
    Lazy<IDataPlaneBindingRepository> binding_repo) : IInfraAccountRadiusSyncService
{
    private Lazy<IXuiApi> Api { get; } = api;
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

        // Docs/50 D2/D7 as amended (2026-12-26): the counter is never reset. The total is
        // the live counter plus the grant's remaining traffic, read right before the write.
        var live_counter = client == null
            ? 0
            : (await Api.Value.GetClientTraffic(radius, account.Username))?.Total ?? 0;

        if (client == null)
        {
            await Api.Value.AddClient(radius, XuiEncoding.BuildClient(account.Username, uuid, renewal, live_counter));
        }
        else
        {
            // Key by the UUID currently live in the panel: statistics are keyed
            // by email, so the update preserves up/down counters even when the
            // UUID drifts from the database (Docs/17 D13 UUID-rotation branch).
            // Docs/46 D5: the live client's subscription fields travel with the
            // update — x-ui replaces the stored client with the payload's
            // object, so the built client echoes them or they are wiped.
            await Api.Value.UpdateClient(radius, client.Uuid,
                XuiEncoding.BuildClient(account.Username, uuid, renewal, live_counter, client));
        }

        // the push never voids the anchor. An existing client that has no binding yet (or
        // one never polled) gets the live counter as its anchor, so the first poll does not
        // charge the client's lifetime counter; a new client starts at zero and needs none.
        var binding = await BindingRepo.Value.GetByAccount(account.Id);

        if (client != null && binding?.CounterAnchor == null)
        {
            binding ??= new DataPlaneBindingEntity { AccountId = account.Id };
            binding.ServerId = radius.Id;
            binding.CounterAnchor = live_counter;
            binding.LastPollAt = null;
            binding.UpdatedAt = DateTime.Now;

            await BindingRepo.Value.Save(binding);
        }
        else if (binding == null)
        {
            await BindingRepo.Value.Save(new DataPlaneBindingEntity
            {
                AccountId = account.Id,
                ServerId = radius.Id,
                UpdatedAt = DateTime.Now,
            });
        }
    }

    /// <summary>
    /// Re-pushes the grant's total after an epoch alarm (a manual counter reset): the live
    /// counter dropped, so the old total would grant the consumed share again.
    /// </summary>
    public async Task RepushGrant(ServerEntity radius, VpnAccountEntity account, RenewalEntity grant)
    {
        var client = await Api.Value.GetClient(radius, account.Username);

        if (client == null) return;

        var live_counter = (await Api.Value.GetClientTraffic(radius, account.Username))?.Total ?? 0;

        await Api.Value.UpdateClient(radius, client.Uuid,
            XuiEncoding.BuildClient(account.Username, client.Uuid, grant, live_counter, client));
    }

    /// <summary>x-ui holds one client state: an ended grant needs no retirement of its own.</summary>
    public Task RetireGrant(ServerEntity radius, VpnAccountEntity account, RenewalEntity ended,
        IReadOnlyCollection<RenewalEntity> keep)
    {
        return Task.CompletedTask;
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
