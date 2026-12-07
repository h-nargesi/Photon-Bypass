using PhotonBypass.Application.Account;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;
using System.Net;
using System.Net.Sockets;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Application.Management;

/// <summary>
/// Admin server CRUD (Docs/20 phase 5, D8). The list returns scalar fields
/// plus a has-config flag and the transport — the stored config never leaves
/// the server. The config modal reads a <em>masked</em> copy and writes back a
/// merge on it (Docs/20 D3), and the SSH private key never travels inside a
/// config: it has its own endpoint and its own payload field (D5). The configs
/// live as files through <see cref="IServerConfigStore"/> (D7) and are written
/// only here — never through the entity. Boundary of Docs/16: nothing here
/// touches the keyed dispatch, adapters or <see cref="ServerFeature"/> itself.
/// </summary>
public interface IServerCrudApplication
{
    Task<ApiResult<List<ServerRowModel>>> GetList();

    /// <summary>The masked config of one row (D2–D3): secrets masked, the private key omitted.</summary>
    Task<ApiResult<ServerConfigModel>> GetConfig(int id);

    Task<ApiResult> Create(SaveServerModel model);

    Task<ApiResult> Update(SaveServerModel model);

    /// <summary>Replaces the config of an existing row; masks keep the stored secrets, the stored key is kept (D3).</summary>
    Task<ApiResult> SetConfig(SetServerConfigModel model);

    /// <summary>Stores or removes the private key of an existing row (D5).</summary>
    Task<ApiResult> SetSshKey(SetServerSshKeyModel model);

    Task<ApiResult> SetActive(int id, bool active);
}

class ServerCrudApplication(
    IServerRepository server_repo,
    Lazy<IRealmRepository> realm_repo,
    Lazy<IVpnAccountRepository> vpn_account_repo,
    Lazy<ISelfServiceGuard> self_service_guard,
    IServerConfigStore config_store) : IServerCrudApplication
{
    // mirror the Server table column sizes (Database/LocalDatabase/Server.sql)
    private const int NameMaxLength = 15;

    private const int DomainMaxLength = 255;

    /// <summary>
    /// Upper bound of <see cref="ServerEntity.CapacityBytes"/> (1 PiB): the admin form takes
    /// gigabytes, so a unit mistake (bytes typed as GB) must not pass (Docs/24 D4).
    /// </summary>
    private const long MaxServerCapacityBytes = 1L << 50;

    /// <summary>The service address every tunnel-mode server row carries (Docs/25 §4.1).</summary>
    private const string LoopbackAddress = "127.0.0.1";

    private const string InvalidIdMessage = "شناسه سرور نامعتبر است!";

    private const string NotFoundMessage = "سرور پیدا نشد!";

    private const string MissingConfigMessage = "کانفیگ ارسالی الزامی است!";

    private IServerRepository ServerRepo { get; } = server_repo;

    private Lazy<IRealmRepository> RealmRepo { get; } = realm_repo;

    private Lazy<IVpnAccountRepository> VpnAccountRepo { get; } = vpn_account_repo;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    private IServerConfigStore Store { get; } = config_store;

    public async Task<ApiResult<List<ServerRowModel>>> GetList()
    {
        await RequireAdmin();

        var servers = await ServerRepo.GetAllServers();

        var realms = await RealmRepo.Value.GetByIds([.. servers.Select(s => s.RealmId).Distinct()]);

        var items = servers.Select(server => new ServerRowModel
        {
            Id = server.Id,
            IsActive = server.IsActive,
            RealmId = server.RealmId,
            Realm = realms.TryGetValue(server.RealmId, out var realm) ? realm.Name : null,
            IpAddress = server.IpAddress,
            Name = server.Name,
            DomainName = server.DomainName,
            CapacityBytes = server.CapacityBytes,
            MaxClients = server.MaxClients,
            OsType = server.OsType,
            Features = server.Features,
            HasConfig = Store.Exists(server.Id),
            // the transport lives inside the config; the list carries only its name
            Transport = server.Config?.Transport ?? ServerTransport.Direct,
            Created = server.Created,
            CreatedTitle = server.Created.ToPersianString(),
        });

        return ApiResult<List<ServerRowModel>>.Success([.. items]);
    }

    public async Task<ApiResult<ServerConfigModel>> GetConfig(int id)
    {
        await RequireAdmin();

        RequireId(id);

        RequireRow(await ServerRepo.GetServerById(id), id);

        var config = await Store.ReadAsync(id);

        return ApiResult<ServerConfigModel>.Success(new ServerConfigModel
        {
            // Exists tells a stored-but-unreadable file apart from none (D6)
            HasConfig = Store.Exists(id),
            HasSshKey = Store.HasSshKey(id),
            Config = config == null ? null : ServerConfigMask.Mask(config),
        });
    }

    public async Task<ApiResult> Create(SaveServerModel model)
    {
        await RequireAdmin();

        CheckKeyChannel(model);
        model = Normalize(model);

        if (model.Config != null)
        {
            // nothing is stored yet: a mask becomes null and the key comes from the key channel
            model.Config = MergeConfig(model.Config, stored: null, stored_key: null, sent_key: model.SshKey);
        }

        await Validate(model, exclude_id: 0);

        await EnsureSingleDataPlane(model.RealmId, server_id: 0, model.Features);

        var server = new ServerEntity
        {
            IsActive = true,
            RealmId = model.RealmId,
            IpAddress = model.IpAddress,
            Name = model.Name,
            DomainName = model.DomainName,
            CapacityBytes = model.CapacityBytes,
            MaxClients = model.MaxClients,
            OsType = model.OsType,
            Features = model.Features,
        };

        // the row first (its identity id names the files), then the files: a
        // failed file write surfaces and leaves a valid row without config
        await ServerRepo.Save(server);

        if (model.Config != null) await WriteConfigAsync(server, model.Config);

        Log.Information("Server created by admin: id={0}, name={1}, realm={2}, features={3}, transport={4}",
            server.Id, server.Name, server.RealmId, server.Features, model.Config?.Transport);

        return ApiResult.Success("سرور ساخته شد.");
    }

    public async Task<ApiResult> Update(SaveServerModel model)
    {
        await RequireAdmin();

        if (model.Id < 1)
        {
            throw new UserException(InvalidIdMessage, $"Server update requires an id: {model.Id}");
        }

        CheckKeyChannel(model);

        // the stored config is needed before the validation: masks merge on it
        // and the tunnel rules run on the merged result
        var server = RequireRow(await ServerRepo.GetServerById(model.Id), model.Id);

        model = Normalize(model);

        if (model.Config != null)
        {
            model.Config = MergeConfig(model.Config, stored: server.Config, stored_key: await Store.ReadKeyAsync(server.Id),
                sent_key: model.SshKey);
        }

        await Validate(model, exclude_id: model.Id);

        await EnsureRealmMoveAllowed(server, model.RealmId);

        await EnsureSingleDataPlane(model.RealmId, server.Id, model.Features);

        server.RealmId = model.RealmId;
        server.IpAddress = model.IpAddress;
        server.Name = model.Name;
        server.DomainName = model.DomainName;
        server.CapacityBytes = model.CapacityBytes;
        server.MaxClients = model.MaxClients;
        server.OsType = model.OsType;
        server.Features = model.Features;

        await ServerRepo.Save(server);

        // a null config keeps the stored files untouched (Docs/20 phase 5: write-without-read)
        if (model.Config != null) await WriteConfigAsync(server, model.Config);

        Log.Information("Server updated by admin: id={0}, name={1}, realm={2}, features={3}",
            server.Id, server.Name, server.RealmId, server.Features);

        return ApiResult.Success("سرور به‌روزرسانی شد.");
    }

    public async Task<ApiResult> SetConfig(SetServerConfigModel model)
    {
        await RequireAdmin();

        RequireId(model.Id);

        if (model.Config == null)
        {
            throw new UserException(MissingConfigMessage, "set-config requires a config.");
        }

        ServerConfigMask.RejectInlineKey(model.Config);

        var server = RequireRow(await ServerRepo.GetServerById(model.Id), model.Id);

        // the stored key is carried over: the config modal never touches it (D5)
        var merged = MergeConfig(model.Config, stored: server.Config, stored_key: await Store.ReadKeyAsync(server.Id), sent_key: null);

        var form = NormalizeConfig(new SaveServerModel { Name = server.Name, Features = server.Features, Config = merged });

        ValidateConfiguration(form);

        await WriteConfigAsync(server, merged);

        Log.Information("Server config replaced by admin: id={0}, name={1}, transport={2}",
            server.Id, server.Name, merged.Transport);

        return ApiResult.Success("کانفیگ سرور ذخیره شد.");
    }

    public async Task<ApiResult> SetSshKey(SetServerSshKeyModel model)
    {
        await RequireAdmin();

        RequireId(model.Id);

        var server = RequireRow(await ServerRepo.GetServerById(model.Id), model.Id);

        var key = ServerConfigMask.NormalizeKey(model.PrivateKey);

        if (key == null && server.Config?.Transport == ServerTransport.SshTunnel)
        {
            throw new UserException(
                "سرور در حالت تانل بدون کلید خصوصی نمی‌ماند؛ ابتدا نحوه‌ی اتصال را تغییر دهید!",
                $"Removing the private key of a tunnel row is refused; switch the transport first. server={server.Id}");
        }

        await Store.WriteKeyAsync(server.Id, key);

        Log.Information("Server ssh key {0} by admin: id={1}, name={2}", key == null ? "removed" : "replaced",
            server.Id, server.Name);

        return ApiResult.Success(key == null ? "کلید خصوصی SSH حذف شد." : "کلید خصوصی SSH ذخیره شد.");
    }

    public async Task<ApiResult> SetActive(int id, bool active)
    {
        await RequireAdmin();

        RequireId(id);

        var server = RequireRow(await ServerRepo.GetServerById(id), id);

        if (active)
        {
            await EnsureSingleDataPlane(server.RealmId, server.Id, server.Features);
        }

        server.IsActive = active;

        await ServerRepo.Save(server);

        Log.Information("Server active flag changed by admin: id={0}, name={1}, active={2}",
            server.Id, server.Name, active);

        return ApiResult.Success(active ? "سرور فعال شد." : "سرور غیرفعال شد.");
    }

    /// <summary>
    /// A server stays with its realm while that realm still has a VPN account
    /// the panel provisions (Active, Suspended or Blocked). Deactivated accounts
    /// are already gone from the router.
    /// </summary>
    private async Task EnsureRealmMoveAllowed(ServerEntity server, int new_realm_id)
    {
        if (server.RealmId == new_realm_id) return;

        if (await VpnAccountRepo.Value.HasManagedAccount(server.RealmId))
        {
            throw new UserException(
                "انتقال سرور به قلمرو دیگر ممکن نیست؛ روی قلمرو فعلی اکانت فعال وجود دارد!",
                $"Realm move refused; realm {server.RealmId} still has a managed VPN account. server={server.Id}");
        }
    }

    /// <summary>
    /// One user-management kind per realm (Docs/17): User Manager, RadiusDesk or x-ui.
    /// NAS access bits (OpenVPN, L2TP, …) are not a management kind. Inactive peers
    /// are ignored because sync only sees active servers.
    /// </summary>
    private async Task EnsureSingleDataPlane(int realm_id, int server_id, ServerFeature features)
    {
        var kind = features & ServerFeature.Radius;

        if (kind == 0) return;

        if (kind is not (ServerFeature.UserManager or ServerFeature.RadiusDesk or ServerFeature.Xui))
        {
            throw new UserException(
                "یک سرور نمی‌تواند هم‌زمان دو نوع مدیریت کاربر داشته باشد!",
                $"Server radius features must be exactly one kind: {kind}");
        }

        var peers = await ServerRepo.GetAllServers();

        var conflict = peers.Any(peer =>
            peer.Id != server_id &&
            peer.IsActive &&
            peer.RealmId == realm_id &&
            (peer.Features & ServerFeature.Radius) is var peer_kind &&
            peer_kind != 0 &&
            peer_kind != kind);

        if (conflict)
        {
            throw new UserException(
                "این قلمرو از قبل سرور مدیریت کاربر دیگری دارد؛ ترکیب دو نوع مدیریت در یک قلمرو مجاز نیست!",
                $"Mixed data-plane realm refused: realm={realm_id}, server={server_id}, kind={kind}");
        }
    }

    private async Task RequireAdmin()
    {
        // defense in depth behind the Admin policy (same as Docs/20 phase 4)
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("مدیریت سرورها فقط برای ادمین مجاز است!",
                $"Server CRUD is admin-only (Docs/20 §3): actor={actor.Username}, type={actor.Type}", 403);
        }
    }

    private static void RequireId(int id)
    {
        if (id < 1)
        {
            throw new UserException(InvalidIdMessage, $"Invalid server id: {id}");
        }
    }

    private static ServerEntity RequireRow(ServerEntity? server, int id) =>
        server ?? throw new UserException(NotFoundMessage, $"Server not found. id:{id}");

    /// <summary>
    /// The key never travels inside a config (D5): an inline one is refused,
    /// and a key sent beside a config needs that config — it is stored in it.
    /// </summary>
    private static void CheckKeyChannel(SaveServerModel model)
    {
        ServerConfigMask.RejectInlineKey(model.Config);

        if (model.SshKey != null && model.Config == null)
        {
            throw new UserException(MissingConfigMessage, "An sshKey is only accepted beside a config.");
        }
    }

    /// <summary>
    /// The config that will be stored for a row: masks restored on the stored
    /// one, and the effective key in place — a sent key wins (a blank removes
    /// it), none sent keeps the stored one. The stored key comes from its own
    /// file, so it survives even a row that has no config yet (Docs/20 D5, D7).
    /// </summary>
    private static ServerConfiguration MergeConfig(ServerConfiguration sent, ServerConfiguration? stored, string? stored_key, string? sent_key)
    {
        var merged = ServerConfigMask.Restore(sent, stored);

        if (merged.SshConfig != null)
        {
            merged.SshConfig.PrivateKey = sent_key == null ? stored_key : ServerConfigMask.NormalizeKey(sent_key);
        }

        return merged;
    }

    private static SaveServerModel Normalize(SaveServerModel model)
    {
        model.IpAddress = model.IpAddress?.Trim() ?? string.Empty;
        model.Name = model.Name?.Trim() ?? string.Empty;
        model.DomainName = model.DomainName?.Trim() ?? string.Empty;

        return NormalizeConfig(model);
    }

    private static SaveServerModel NormalizeConfig(SaveServerModel model)
    {
        if (model.Config?.SshConfig is { } ssh)
        {
            // the stored pin is canonical whatever shape it was pasted in (Docs/25 §4.6)
            var pin = SshTunnelConfig.NormalizeHostKeyPin(ssh.HostKeySha256);

            ssh.HostKeySha256 = pin.Length < 1 ? null : pin;
            ssh.Username = ssh.Username?.Trim() ?? string.Empty;
            ssh.PrivateKey = string.IsNullOrWhiteSpace(ssh.PrivateKey) ? null : ssh.PrivateKey.Trim();
        }

        return model;
    }

    /// <summary>
    /// Channel rules of the server config (Docs/25 §4.6). The direct transport
    /// still accepts a row without key and pin; the tunnel transport refuses
    /// anything it cannot authenticate or pin with.
    /// </summary>
    private static void ValidateConfiguration(SaveServerModel model)
    {
        var config = model.Config!;

        var tunnel = config.Transport == ServerTransport.SshTunnel;

        var ssh = config.SshConfig;

        if (ssh != null && ssh.Port is < 1 or > 65535)
        {
            throw new UserException("پورت SSH نامعتبر است!", $"SshConfig.Port must be in 1..65535: {ssh.Port}");
        }

        if (tunnel)
        {
            if (ssh == null || ssh.Username.Length < 1)
            {
                throw new UserException("برای حالت تانل، کاربر SSH الزامی است!",
                    $"SshTunnel requires SshConfig with a Username: server '{model.Name}'");
            }

            if (string.IsNullOrWhiteSpace(ssh.PrivateKey))
            {
                throw new UserException("برای حالت تانل، فایل کلید خصوصی SSH را آپلود کنید!",
                    $"SshTunnel requires an uploaded OpenSSH private key (Docs/20 D5): server '{model.Name}'");
            }

            if (!SshTunnelConfig.HasOpenSshKey(ssh.PrivateKey))
            {
                throw new UserException("کلید خصوصی SSH معتبر نیست!",
                    $"SshTunnel requires an OpenSSH private key ({SshTunnelConfig.OpenSshKeyHeader}): server '{model.Name}'");
            }

            if (!SshTunnelConfig.IsValidHostKeyPin(ssh.HostKeySha256))
            {
                throw new UserException("کلید میزبان (host key) ثبت نشده یا نامعتبر است!",
                    $"SshTunnel requires HostKeySha256 as SHA256:<43 base64 characters>; run the connection test to discover it: server '{model.Name}'");
            }
        }

        var web = config.WebApiConfig;

        var xui = (model.Features & ServerFeature.Xui) != 0;

        var user_manager = (model.Features & ServerFeature.UserManager) != 0;

        if (xui && web == null)
        {
            throw new UserException("برای سرور x-ui پیکربندی وب لازم است!",
                $"Servers with the Xui feature need WebApiConfig: server '{model.Name}'");
        }

        if (tunnel)
        {
            if (xui)
            {
                if (web!.HostName != LoopbackAddress || web.Port == null || web.Ssl)
                {
                    throw new UserException("در حالت تانل، آدرس پنل x-ui باید `127.0.0.1` با پورت مشخص و بدون SSL باشد!",
                        $"SshTunnel needs WebApiConfig.HostName=127.0.0.1, a Port and Ssl=false for x-ui servers: server '{model.Name}'");
                }
            }
            // only a server with a service to reach needs the service address; a NAS that is only
            // reached over SSH (scripts, OpenVPN files) carries no web configuration
            else if (user_manager && (web == null || web.HostName != LoopbackAddress || web.Port == null))
            {
                throw new UserException("در حالت تانل، آدرس سرویس باید `127.0.0.1` با پورت مشخص باشد!",
                    $"SshTunnel needs WebApiConfig.HostName=127.0.0.1 and a Port: server '{model.Name}'");
            }
        }

        // the panel login needs both; a row without them could only be saved to fail at its first request
        if (xui && (string.IsNullOrWhiteSpace(web!.Username) || string.IsNullOrWhiteSpace(web.Password)))
        {
            throw new UserException("برای سرور x-ui اعتبار پنل لازم است!",
                $"Servers with the Xui feature need WebApiConfig.Username and Password: server '{model.Name}'");
        }

        if (user_manager &&
            (web == null || string.IsNullOrWhiteSpace(web.Username) || string.IsNullOrWhiteSpace(web.Password)))
        {
            throw new UserException("برای User Manager اعتبار API لازم است!",
                $"Servers with the UserManager feature need WebApiConfig.Username and Password: server '{model.Name}'");
        }
    }

    private async Task Validate(SaveServerModel model, int exclude_id)
    {
        if (!IsValidIPv4(model.IpAddress))
        {
            throw new UserException("آدرس IP سرور نامعتبر است!",
                $"Server IP must be a valid IPv4 (column is varchar(15)): {model.IpAddress}");
        }

        if (model.Name.Length < 1 || model.Name.Length > NameMaxLength)
        {
            throw new UserException("نام سرور نامعتبر است!",
                $"Server name length must be 1..{NameMaxLength}: '{model.Name}'");
        }

        if (model.DomainName.Length < 1 || model.DomainName.Length > DomainMaxLength)
        {
            throw new UserException("دامنه سرور نامعتبر است!",
                $"Server domain length must be 1..{DomainMaxLength}: '{model.DomainName}'");
        }

        if (model.CapacityBytes < 1)
        {
            throw new UserException("ظرفیت ترافیک سرور نامعتبر است!",
                $"Server capacity must be positive (bytes): {model.CapacityBytes}");
        }

        if (model.CapacityBytes > MaxServerCapacityBytes)
        {
            throw new UserException("ظرفیت ترافیک سرور بیش از حد بزرگ است!",
                $"Server capacity must not exceed {MaxServerCapacityBytes} bytes (1 PiB): {model.CapacityBytes}");
        }

        if (model.MaxClients is < 1)
        {
            throw new UserException("سقف تعداد کاربر سرور نامعتبر است!",
                $"Server max-clients must be null or >= 1: {model.MaxClients}");
        }

        if (!Enum.IsDefined(model.OsType))
        {
            throw new UserException("سیستم‌عامل سرور نامعتبر است!", $"Unknown server OS type: {model.OsType}");
        }

        if (model.Features == 0 || (model.Features & ~KnownFeatures) != 0)
        {
            throw new UserException("قابلیت‌های انتخاب‌شده برای سرور نامعتبر است!",
                $"Server features must be non-zero known ServerFeature bits: {model.Features}");
        }

        if (model.Config != null) ValidateConfiguration(model);

        var realms = await RealmRepo.Value.GetByIds([model.RealmId]);

        if (!realms.ContainsKey(model.RealmId))
        {
            throw new UserException("قلمرو سرور نامعتبر است!", $"Unknown realm id: {model.RealmId}");
        }

        await EnsureNoConflicts(model, exclude_id);
    }

    private async Task EnsureNoConflicts(SaveServerModel model, int exclude_id)
    {
        // duplicates would break the singleton lookups (GetServerIdByIpAddress)
        // and silently collapse per-realm NAS selection — same 409 contract as
        // the account unique fields (Docs/20 phase 4)
        var conflicts = await ServerRepo.FindConflicts(model.IpAddress, model.Name, model.DomainName, exclude_id);

        if (conflicts.Count < 1) return;

        if (conflicts.Any(s => s.IpAddress.Equals(model.IpAddress, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UserException("این آدرس IP روی سرور دیگری ثبت شده است!",
                $"Duplicate server IP: {model.IpAddress}", 409);
        }

        if (conflicts.Any(s => s.Name.Equals(model.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UserException("این نام سرور قبلا استفاده شده است!",
                $"Duplicate server name: {model.Name}", 409);
        }

        throw new UserException("این دامنه روی سرور دیگری ثبت شده است!",
            $"Duplicate server domain: {model.DomainName}", 409);
    }

    /// <summary>
    /// The config of a row as files (Docs/20 D7, D9): the config file without
    /// the key, then the key file — a blank key removes it, so both always
    /// describe the same state.
    /// </summary>
    private async Task WriteConfigAsync(ServerEntity server, ServerConfiguration config)
    {
        await Store.WriteAsync(server.Id, config);
        await Store.WriteKeyAsync(server.Id, config.SshConfig?.PrivateKey);
    }

    private static bool IsValidIPv4(string ip)
    {
        if (ip.Length > 15) return false;

        return IPAddress.TryParse(ip, out var parsed) &&
               parsed.AddressFamily == AddressFamily.InterNetwork;
    }

    private static readonly ServerFeature KnownFeatures =
        Enum.GetValues<ServerFeature>().Aggregate((current, feature) => current | feature);
}
