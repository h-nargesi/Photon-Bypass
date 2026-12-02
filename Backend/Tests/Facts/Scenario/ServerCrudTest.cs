using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Infra.Services;
using PhotonBypass.Test.Initializer;
using Dapper;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// Admin server CRUD endpoints over real HTTP (Docs/20 phase 5, D8) against
/// the file-backed configuration store (D7–D12): the list carries scalars +
/// has-config + the transport only (no config ever leaves the server), the
/// configs live as <c>&lt;id&gt;.config</c> / <c>&lt;id&gt;.key</c> files in
/// the fixture's folder while the legacy column stays empty (the startup
/// sweep migrated the seeded row), the config modal reads a masked copy and
/// merges on it (D3), the private key travels only through its own channel
/// and never inside a config (D5), duplicates on identity fields are 409, and
/// the lifecycle toggle replaces the one-way deactivate.
/// </summary>
public class ServerCrudTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    private const string ScenarioIp = "192.168.56.12";

    private const string ScenarioName = "MK-Scenario";

    /// <summary>The mask sentinel of the config modal (Docs/20 D3).</summary>
    private const string Mask = "••••••";

    private const string InlineKeyMessage = "کلید خصوصی SSH فقط با آپلود فایل ثبت می‌شود؛ داخل کانفیگ پذیرفته نمی‌شود!";

    /// <summary>Camel-case save payload — <c>realm_id</c> null resolves the first active realm live; <c>ssh_key</c> rides beside the config (Docs/20 D5).</summary>
    private async Task<(short Code, string? Message)> SaveServer(
        bool create, string name, string domain, string ip, object? config = null,
        int? realm_id = null, long? features = null, int id = 0, int status = 2, string? ssh_key = null)
    {
        if (realm_id == null)
        {
            using var scope = ServiceProvider.CreateScope();
            var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();

            realm_id = (await realm_repo.FetchAllActiveRealm()).First().Id;
        }

        var response = await Client.PostAsJsonAsync(create ? "/api/server/create" : "/api/server/update", new
        {
            id,
            ipAddress = ip,
            name,
            domainName = domain,
            realmId = realm_id,
            capacityBytes = 10_737_418_240L,
            osType = 1,
            features = features ?? 0x802, // UserManager | V2ray
            config,
            sshKey = ssh_key,
        });

        return await Reply(response, status);
    }

    /// <summary>The answer of a config-modal call: the <c>data</c> object of a success, nothing to read on a refusal.</summary>
    private async Task<JsonElement> ServerConfig(int id, int status = 2)
    {
        var response = await Client.GetAsync($"/api/server/config?id={id}");
        var result = await CheckResponse<JsonElement>(response, status);

        return status == 2 ? result!.Data : default;
    }

    private async Task<(short Code, string? Message)> SetServerConfig(int id, object config, int status = 2)
    {
        return await Reply(await Client.PostAsJsonAsync("/api/server/set-config", new { id, config }), status);
    }

    private async Task<(short Code, string? Message)> SetServerSshKey(int id, string? private_key, int status = 2)
    {
        return await Reply(await Client.PostAsJsonAsync("/api/server/set-ssh-key", new { id, privateKey = private_key }), status);
    }

    /// <summary>The envelope of an answer: its code and message (an error carries the user message, a success the confirmation).</summary>
    private static async Task<(short Code, string? Message)> Reply(HttpResponseMessage response, int status)
    {
        var result = await CheckResponse<JsonElement>(response, status);

        return (result!.Code, result.Message);
    }

    /// <summary>The web configuration a User Manager server needs (Docs/25 §4.6).</summary>
    private static object WebApi(string password) => new { hostName = ScenarioIp, port = 8728, username = "admin", password };

    /// <summary>A row as every read path sees it: scalars plus the config the repository attached from the store (Docs/20 D12).</summary>
    private async Task<ServerEntity> FetchRow(string name)
    {
        using var scope = ServiceProvider.CreateScope();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();

        return (await server_repo.GetAllServers()).Single(s => s.Name == name);
    }

    private string ConfigFile(int id) => Path.Combine(factory.ConfigDirectory, id + ".config");

    private string KeyFile(int id) => Path.Combine(factory.ConfigDirectory, id + ".key");

    /// <summary>The legacy column of a row, read raw: NULL since the files carry the config (Docs/20 D10).</summary>
    private async Task<string?> LegacyColumnAsync(int id)
    {
        using var scope = ServiceProvider.CreateScope();
        var connection = scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;

        // awaited inside the scope: the scoped connection must stay alive until the read is done
        return await connection.ExecuteScalarAsync<string?>("select Config from Server where Id = @id", new { id });
    }

    private static async Task RunMigrationAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();

        await scope.ServiceProvider.GetRequiredService<LegacyServerConfigMigration>().StartAsync(CancellationToken.None);
    }

    [Fact]
    public async Task List_AdminOnly_ReturnsScalarsWithoutConfig()
    {
        // plain user and manager are refused by the Admin policy (Docs/20 §3)
        await Register("srv_user77", "77", "Passw0rd1");
        await Login("srv_user77", "Passw0rd1");
        await ServerList(status: 403);

        var manager = "srv_manager71";

        await InsertAccount(manager, UserTypes.AllowSelfService, AccountRole.Manager);
        await Login(manager, "Passw0rd1");
        await ServerList(status: 403);

        await Login("admin", "admin");

        var raw = await (await Client.GetAsync("/api/server/list")).Content.ReadAsStringAsync();

        // neither the config structure nor the protected blob ever leaks
        Assert.DoesNotContain("sshConfig", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("webApiConfig", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("databaseInfo", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("protected:", raw);

        var rows = await ServerList();

        var seeded = Assert.Single(rows, r => r["name"] == ScenarioName);

        Assert.Equal(ScenarioIp, seeded["ipAddress"]);
        Assert.Equal("True", seeded["hasConfig"]); // the seeded row carries a plaintext config
        Assert.Equal("True", seeded["isActive"]);
        Assert.Equal("Abr01", seeded["realm"]);
        Assert.Equal("1026", seeded["features"]); // 0x402 — UserManager | Ovpn
        Assert.Equal("Direct", seeded["transport"]); // its config names no transport
    }

    [Fact]
    public async Task List_CarriesTheTransportAsItsName_AndNothingOfTheConfig()
    {
        await Login("admin", "admin");

        await SaveServer(create: true, name: "SRV-TunnelList", domain: "tunnellist", ip: "10.79.0.5",
            config: TunnelConfig(), ssh_key: OpenSshKey);

        var raw = await (await Client.GetAsync("/api/server/list")).Content.ReadAsStringAsync();
        var rows = await ServerList();

        var tunnel = Assert.Single(rows, r => r["name"] == "SRV-TunnelList");

        Assert.Equal("SshTunnel", tunnel["transport"]);
        Assert.Contains("\"transport\":\"SshTunnel\"", raw);
        Assert.DoesNotContain("sshConfig", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OpenSshKey, raw);
    }

    [Fact]
    public async Task Create_ProtectsConfigAndValidates()
    {
        await Login("admin", "admin");

        var secret = "S3cret-Scenario!";

        // a Radius server carries its web configuration too (Docs/25 §4.6)
        await SaveServer(create: true, name: "SRV-New72", domain: "new72", ip: "10.72.0.1",
            config: new { sshConfig = new { username = "root", password = secret, port = 22 }, webApiConfig = WebApi(secret) });

        // validation matrix → friendly 400s
        await SaveServer(create: true, name: "SRV-BadIp", domain: "badip", ip: "300.1.1.1", status: 4);
        await SaveServer(create: true, name: new string('n', 16), domain: "badname", ip: "10.72.0.2", status: 4);
        await SaveServer(create: true, name: "SRV-BadDom", domain: new string('d', 256), ip: "10.72.0.3", status: 4);
        await SaveServer(create: true, name: "SRV-BadRealm", domain: "badrealm", ip: "10.72.0.4",
            realm_id: 999_999, status: 4);
        await SaveServer(create: true, name: "SRV-NoFeat", domain: "nofeat", ip: "10.72.0.5", features: 0, status: 4);

        // duplicate identity against the seeded scenario row → 409
        await SaveServer(create: true, name: "SRV-Dup73", domain: "dup73", ip: ScenarioIp, status: 409);
        await SaveServer(create: true, name: ScenarioName, domain: "dup74", ip: "10.72.0.9", status: 409);

        var created = await FetchRow("SRV-New72");

        Assert.True(created.IsActive);
        Assert.Null(created.JsonConfig); // the legacy column stays empty: the config lives as a file (D7, D10)
        Assert.True(File.Exists(ConfigFile(created.Id)));
        Assert.Equal(secret, created.Config!.SshConfig!.Password);
        Assert.False(File.Exists(KeyFile(created.Id)), "no key was sent: no key file");

        // the secret never appears in the list response
        var raw = await (await Client.GetAsync("/api/server/list")).Content.ReadAsStringAsync();

        Assert.DoesNotContain(secret, raw);

        var rows = await ServerList();
        var row = Assert.Single(rows, r => r["name"] == "SRV-New72");

        Assert.Equal("True", row["hasConfig"]);
    }

    [Fact]
    public async Task Update_WriteWithoutRead_ReplacesOnDemand()
    {
        await Login("admin", "admin");

        const string secret0 = "first-secret";

        await SaveServer(create: true, name: "SRV-Upd75", domain: "upd75", ip: "10.75.0.1",
            config: new { sshConfig = new { username = "root", password = secret0 }, webApiConfig = WebApi(secret0) });

        var seeded = await FetchRow("SRV-Upd75");
        var stored_text = File.ReadAllText(ConfigFile(seeded.Id));

        Assert.Contains(secret0, stored_text);

        // scalars-only update: the stored file is carried over byte-for-byte
        await SaveServer(create: false, name: "SRV-Upd75B", domain: "upd75", ip: "10.75.0.1",
            realm_id: seeded.RealmId, id: seeded.Id);

        Assert.Equal(stored_text, File.ReadAllText(ConfigFile(seeded.Id)));

        // config update: replaced wholesale
        await SaveServer(create: false, name: "SRV-Upd75B", domain: "upd75", ip: "10.75.0.1",
            realm_id: seeded.RealmId, id: seeded.Id,
            config: new { sshConfig = new { username = "root", password = "second-secret" }, webApiConfig = WebApi("second-secret") });

        Assert.NotEqual(stored_text, File.ReadAllText(ConfigFile(seeded.Id)));
        Assert.Equal("second-secret", (await FetchRow("SRV-Upd75B")).Config!.SshConfig!.Password);
        Assert.Null(await LegacyColumnAsync(seeded.Id));

        // unknown id / missing id → friendly 400s
        await SaveServer(create: false, name: "Ghost", domain: "ghost", ip: "10.75.0.9",
            realm_id: seeded.RealmId, id: 999_999, status: 4);

        await SaveServer(create: false, name: "NoId", domain: "noid", ip: "10.75.0.8",
            realm_id: seeded.RealmId, id: 0, status: 4);
    }

    [Fact]
    public async Task ConnectionTest_IsAdminOnly()
    {
        // plain user and manager are refused by the Admin policy (Docs/20 §3)
        await Register("srv_user78", "78", "Passw0rd1");
        await Login("srv_user78", "Passw0rd1");
        await AssertConnectionTestRefused();

        await InsertAccount("srv_manager72", UserTypes.AllowSelfService, AccountRole.Manager);
        await Login("srv_manager72", "Passw0rd1");
        await AssertConnectionTestRefused();
    }

    [Fact]
    public async Task ConnectionTest_UnreachableSshEndpoint_StopsAtTheTcpStep()
    {
        await Login("admin", "admin");

        using var reservation = new TcpListener(IPAddress.Loopback, 0);

        reservation.Start();

        var closed = ((IPEndPoint)reservation.LocalEndpoint).Port;

        reservation.Stop();

        // nothing is saved: the unsaved form is tested as sent
        var response = await Client.PostAsJsonAsync("/api/server/test-connection", new
        {
            id = 0,
            ipAddress = "127.0.0.1",
            name = "SRV-Probe",
            features = 0x800,
            config = new { sshConfig = new { username = "root", port = closed } },
        });

        await CheckResponse(response);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var data = json.RootElement.GetProperty("data");

        Assert.False(data.GetProperty("passed").GetBoolean());

        var step = Assert.Single(data.GetProperty("steps").EnumerateArray());

        Assert.Equal("tcp", step.GetProperty("step").GetString());
        Assert.Contains("ConnectionRefused", step.GetProperty("detail").GetString());

        var stored = await FetchAllNames();

        Assert.DoesNotContain("SRV-Probe", stored);
    }

    [Fact]
    public async Task Create_BindsTheTunnelTransportFromTheJsonBody_AndTheKeyFromItsOwnField()
    {
        await Login("admin", "admin");

        // the key rides beside the config, never inside it (Docs/20 D5)
        await SaveServer(create: true, name: "SRV-Tunnel79", domain: "tunnel79", ip: "10.79.0.1",
            config: TunnelConfig(), ssh_key: OpenSshKey);

        var created = await FetchRow("SRV-Tunnel79");

        Assert.Null(created.JsonConfig);
        Assert.Equal(ServerTransport.SshTunnel, created.Config!.Transport);
        Assert.Equal("panel", created.Config.SshConfig!.Username);
        Assert.Equal(PinnedKey, created.Config.SshConfig.HostKeySha256);
        Assert.Equal(OpenSshKey, created.Config.SshConfig.PrivateKey);

        // the tunnel rules of Docs/25 §4.6 are enforced over HTTP as friendly 400s
        var bad_key = await SaveServer(create: true, name: "SRV-Tunnel80", domain: "tunnel80", ip: "10.79.0.2",
            config: TunnelConfig(), ssh_key: "-----BEGIN RSA PRIVATE KEY-----", status: 4);

        Assert.Equal("کلید خصوصی SSH معتبر نیست!", bad_key.Message);

        var bad_pin = await SaveServer(create: true, name: "SRV-Tunnel81", domain: "tunnel81", ip: "10.79.0.3",
            config: TunnelConfig(pin: null), ssh_key: OpenSshKey, status: 4);

        Assert.Equal("کلید میزبان (host key) ثبت نشده یا نامعتبر است!", bad_pin.Message);

        // no key anywhere: the upload is requested
        var missing = await SaveServer(create: true, name: "SRV-Tunnel82", domain: "tunnel82", ip: "10.79.0.4",
            config: TunnelConfig(), status: 4);

        Assert.Equal("برای حالت تانل، فایل کلید خصوصی SSH را آپلود کنید!", missing.Message);

        // an inline key in the config is refused
        var inline = await SaveServer(create: true, name: "SRV-Tunnel83", domain: "tunnel83", ip: "10.79.0.6",
            config: TunnelConfigWithInlineKey(OpenSshKey), status: 4);

        Assert.Equal(InlineKeyMessage, inline.Message);
        Assert.DoesNotContain("SRV-Tunnel83", await FetchAllNames());
    }

    private async Task AssertConnectionTestRefused()
    {
        await CheckResponse(await Client.PostAsJsonAsync("/api/server/test-connection", new { id = 1 }), 403);
    }

    private async Task<List<string>> FetchAllNames()
    {
        using var scope = ServiceProvider.CreateScope();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();

        return [.. (await server_repo.GetAllServers()).Select(server => server.Name)];
    }

    private const string OpenSshKey =
        "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----";

    private const string OpenSshKey2 =
        "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkBBBBB\n-----END OPENSSH PRIVATE KEY-----";

    private const string PinnedKey = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    /// <summary>A tunnel config without its key — the key goes in the <c>sshKey</c> field (D5).</summary>
    private static object TunnelConfig(string? pin = PinnedKey) => new
    {
        transport = "SshTunnel",
        sshConfig = new { username = "panel", port = 22, hostKeySha256 = pin },
        webApiConfig = new { hostName = "127.0.0.1", port = 8728, username = "admin", password = "api-secret" },
    };

    /// <summary>A tunnel config that smuggles the key inside: refused on every endpoint that takes a config.</summary>
    private static object TunnelConfigWithInlineKey(string key) => new
    {
        transport = "SshTunnel",
        sshConfig = new { username = "panel", port = 22, privateKey = key, hostKeySha256 = PinnedKey },
        webApiConfig = new { hostName = "127.0.0.1", port = 8728, username = "admin", password = "api-secret" },
    };

    [Fact]
    public async Task SetActive_TogglesLifecycle()
    {
        await Login("admin", "admin");

        await SaveServer(create: true, name: "SRV-Act76", domain: "act76", ip: "10.76.0.1");

        var id = (await FetchRow("SRV-Act76")).Id;

        await ServerSetActive(id, false);
        Assert.False((await FetchRow("SRV-Act76")).IsActive);

        await ServerSetActive(id, true);
        Assert.True((await FetchRow("SRV-Act76")).IsActive);

        await ServerSetActive(999_999, false, status: 4);
        await ServerSetActive(0, true, status: 4);
    }

    // --- the config modal: masked read, merge on the mask, the key channel (Docs/20 D2–D5) ---

    [Fact]
    public async Task Config_AndItsWrites_AreAdminOnly_NeedAnId()
    {
        await Register("srv_user80", "80", "Passw0rd1");
        await Login("srv_user80", "Passw0rd1");
        await AssertConfigRefused();

        await InsertAccount("srv_manager73", UserTypes.AllowSelfService, AccountRole.Manager);
        await Login("srv_manager73", "Passw0rd1");
        await AssertConfigRefused();

        await Login("admin", "admin");

        // a missing id is a 400 before the row is looked up; an unknown one names the missing row
        await CheckResponse(await Client.GetAsync("/api/server/config"), 4);
        await CheckResponse(await Client.GetAsync("/api/server/config?id=0"), 4);
        await ServerConfig(999_999, 4);

        Assert.Equal("سرور پیدا نشد!", (await SetServerConfig(999_999, TunnelConfig(), 4)).Message);
        Assert.Equal("شناسه سرور نامعتبر است!", (await SetServerConfig(0, TunnelConfig(), 4)).Message);
        Assert.Equal("سرور پیدا نشد!", (await SetServerSshKey(999_999, OpenSshKey, 4)).Message);
    }

    private async Task AssertConfigRefused()
    {
        await CheckResponse(await Client.GetAsync("/api/server/config?id=1"), 403);
        await CheckResponse(await Client.PostAsJsonAsync("/api/server/set-config", new { id = 1, config = TunnelConfig() }), 403);
        await CheckResponse(await Client.PostAsJsonAsync("/api/server/set-ssh-key", new { id = 1, privateKey = OpenSshKey }), 403);
    }

    [Fact]
    public async Task Config_ReturnsTheMaskedConfig_WithNoStore()
    {
        await Login("admin", "admin");

        const string secret = "S3cret-Scenario!";

        await CreateTunnelRowAsync("SRV-Cfg83", "10.83.0.1", secret);

        var id = (await FetchRow("SRV-Cfg83")).Id;
        var response = await Client.GetAsync($"/api/server/config?id={id}");

        await CheckResponse(response);

        var raw = await response.Content.ReadAsStringAsync();

        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl.NoStore);

        using var json = JsonDocument.Parse(raw);

        var data = json.RootElement.GetProperty("data");

        Assert.True(data.GetProperty("hasConfig").GetBoolean());
        Assert.True(data.GetProperty("hasSshKey").GetBoolean());

        var config = data.GetProperty("config");

        Assert.Equal("SshTunnel", config.GetProperty("transport").GetString());
        Assert.Equal("panel", config.GetProperty("sshConfig").GetProperty("username").GetString());
        Assert.Equal(PinnedKey, config.GetProperty("sshConfig").GetProperty("hostKeySha256").GetString());

        // the four secrets carry the sentinel; the key is omitted, not even as null
        Assert.Equal(Mask, config.GetProperty("sshConfig").GetProperty("passPhrase").GetString());
        Assert.Equal(Mask, config.GetProperty("webApiConfig").GetProperty("password").GetString());
        Assert.False(config.GetProperty("sshConfig").TryGetProperty("privateKey", out _));

        Assert.DoesNotContain(secret, raw);
        Assert.DoesNotContain("phrase-secret", raw);
        Assert.DoesNotContain(OpenSshKey, raw);
        Assert.DoesNotContain("protected:", raw);
    }

    [Fact]
    public async Task Config_OfAConfigLessRow_ReportsNone()
    {
        await Login("admin", "admin");

        await SaveServer(create: true, name: "SRV-Cfg84", domain: "cfg84", ip: "10.83.0.2");

        var data = await ServerConfig((await FetchRow("SRV-Cfg84")).Id);

        Assert.False(data.GetProperty("hasConfig").GetBoolean());
        Assert.False(data.GetProperty("hasSshKey").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("config").ValueKind);
    }

    /// <summary>A tunnel row with a masked pass phrase and the given panel password, key uploaded beside the config.</summary>
    private async Task<(short Code, string? Message)> CreateTunnelRowAsync(string name, string ip, string web_password) =>
        await SaveServer(create: true, name: name, domain: name.ToLowerInvariant(), ip: ip,
            config: new
            {
                transport = "SshTunnel",
                sshConfig = new { username = "panel", port = 22, passPhrase = "phrase-secret", hostKeySha256 = PinnedKey },
                webApiConfig = new { hostName = "127.0.0.1", port = 8728, username = "admin", password = web_password },
            }, ssh_key: OpenSshKey);

    [Fact]
    public async Task SetConfig_WithMasks_KeepsTheStoredSecretsAndTheStoredKey()
    {
        await Login("admin", "admin");

        const string secret = "S3cret-Scenario!";
        const string phrase = "phrase-secret";

        await CreateTunnelRowAsync("SRV-Cfg85", "10.83.0.3", secret);

        var id = (await FetchRow("SRV-Cfg85")).Id;

        // the masked read with one change: the panel port; the secrets stay masked
        var masked = (await ServerConfig(id)).GetProperty("config");

        Assert.Equal(8728, masked.GetProperty("webApiConfig").GetProperty("port").GetInt32());

        var edited = new Dictionary<string, object?>
        {
            ["transport"] = "SshTunnel",
            ["sshConfig"] = new Dictionary<string, object?> { ["username"] = "panel", ["port"] = 22, ["passPhrase"] = Mask, ["hostKeySha256"] = PinnedKey },
            ["webApiConfig"] = new Dictionary<string, object?> { ["hostName"] = "127.0.0.1", ["port"] = 2053, ["username"] = "admin", ["password"] = Mask },
        };

        var saved = await SetServerConfig(id, edited);

        Assert.Equal("کانفیگ سرور ذخیره شد.", saved.Message);

        var stored = (await FetchRow("SRV-Cfg85")).Config!;

        Assert.Equal(2053, stored.WebApiConfig!.Port);
        Assert.Equal(secret, stored.WebApiConfig.Password);
        Assert.Equal(phrase, stored.SshConfig!.PassPhrase);
        Assert.Equal(OpenSshKey, stored.SshConfig.PrivateKey); // the config modal never touches the key

        // per-field: replace one secret, clear another
        edited["webApiConfig"] = new Dictionary<string, object?> { ["hostName"] = "127.0.0.1", ["port"] = 2053, ["username"] = "admin", ["password"] = "rotated-secret" };
        edited["sshConfig"] = new Dictionary<string, object?> { ["username"] = "panel", ["port"] = 22, ["hostKeySha256"] = PinnedKey };

        await SetServerConfig(id, edited);

        stored = (await FetchRow("SRV-Cfg85")).Config!;

        Assert.Equal("rotated-secret", stored.WebApiConfig!.Password);
        Assert.Null(stored.SshConfig!.PassPhrase);
        Assert.Equal(OpenSshKey, stored.SshConfig.PrivateKey);
    }

    [Fact]
    public async Task SetConfig_RefusesAnInlineKey_AndAConfigLessBody()
    {
        await Login("admin", "admin");

        await CreateTunnelRowAsync("SRV-Cfg86", "10.83.0.4", "api-secret");

        var id = (await FetchRow("SRV-Cfg86")).Id;
        var before = (await FetchRow("SRV-Cfg86")).JsonConfig;

        var inline = await SetServerConfig(id, TunnelConfigWithInlineKey(OpenSshKey2), 4);

        Assert.Equal(InlineKeyMessage, inline.Message);
        Assert.Equal(before, (await FetchRow("SRV-Cfg86")).JsonConfig);

        Assert.Equal("کانفیگ ارسالی الزامی است!", (await Reply(await Client.PostAsJsonAsync("/api/server/set-config", new { id }), 4)).Message);
    }

    [Fact]
    public async Task SetSshKey_RoundTrip()
    {
        await Login("admin", "admin");

        await CreateTunnelRowAsync("SRV-Key87", "10.83.0.5", "api-secret");

        var id = (await FetchRow("SRV-Key87")).Id;

        // replace
        Assert.Equal("کلید خصوصی SSH ذخیره شد.", (await SetServerSshKey(id, OpenSshKey2)).Message);
        Assert.Equal(OpenSshKey2, (await FetchRow("SRV-Key87")).Config!.SshConfig!.PrivateKey);

        // a tunnel row does not stay without a key
        var refused = await SetServerSshKey(id, null, 4);

        Assert.Equal("سرور در حالت تانل بدون کلید خصوصی نمی‌ماند؛ ابتدا نحوه‌ی اتصال را تغییر دهید!", refused.Message);
        Assert.Equal(OpenSshKey2, (await FetchRow("SRV-Key87")).Config!.SshConfig!.PrivateKey);

        // bad shapes
        Assert.Equal("کلید خصوصی SSH معتبر نیست!", (await SetServerSshKey(id, "-----BEGIN RSA PRIVATE KEY-----", 4)).Message);
        Assert.Equal("حجم فایل کلید بیش از حد مجاز است!",
            (await SetServerSshKey(id, "-----BEGIN OPENSSH PRIVATE KEY-----\n" + new string('x', 65_536), 4)).Message);

        // a Direct row takes a key and loses it on a blank; the rest of its config stays
        await SaveServer(create: true, name: "SRV-Key88", domain: "key88", ip: "10.83.0.6",
            config: new
            {
                sshConfig = new { username = "root", password = "ssh-secret", port = 22 },
                webApiConfig = WebApi("api-secret"),
            });

        var direct = (await FetchRow("SRV-Key88")).Id;

        Assert.Equal("کلید خصوصی SSH ذخیره شد.", (await SetServerSshKey(direct, OpenSshKey)).Message);
        Assert.Equal(OpenSshKey, (await FetchRow("SRV-Key88")).Config!.SshConfig!.PrivateKey);
        Assert.True((await ServerConfig(direct)).GetProperty("hasSshKey").GetBoolean());

        Assert.Equal("کلید خصوصی SSH حذف شد.", (await SetServerSshKey(direct, "  ")).Message);
        Assert.Null((await FetchRow("SRV-Key88")).Config!.SshConfig!.PrivateKey);
        Assert.Equal("api-secret", (await FetchRow("SRV-Key88")).Config!.WebApiConfig!.Password);
    }

    [Fact]
    public async Task Update_WithAMaskedConfig_KeepsTheStoredSecret_AndTheKeyFieldReplacesTheKey()
    {
        await Login("admin", "admin");

        const string secret = "S3cret-Scenario!";

        await CreateTunnelRowAsync("SRV-Upd89", "10.83.0.7", secret);

        var id = (await FetchRow("SRV-Upd89")).Id;

        // the mask keeps the stored secret; no key sent keeps the stored key
        await SaveServer(create: false, name: "SRV-Upd89", domain: "srv-upd89", ip: "10.83.0.7", id: id,
            config: new
            {
                transport = "SshTunnel",
                sshConfig = new { username = "panel", port = 23, hostKeySha256 = PinnedKey },
                webApiConfig = new { hostName = "127.0.0.1", port = 8728, username = "admin", password = Mask },
            });

        var stored = (await FetchRow("SRV-Upd89")).Config!;

        Assert.Equal(secret, stored.WebApiConfig!.Password);
        Assert.Equal(23, stored.SshConfig!.Port);
        Assert.Equal(OpenSshKey, stored.SshConfig.PrivateKey);

        // the sshKey field replaces the stored key; an inline one is refused and changes nothing
        await SaveServer(create: false, name: "SRV-Upd89", domain: "srv-upd89", ip: "10.83.0.7", id: id,
            config: TunnelConfig(), ssh_key: OpenSshKey2);

        Assert.Equal(OpenSshKey2, (await FetchRow("SRV-Upd89")).Config!.SshConfig!.PrivateKey);

        var inline = await SaveServer(create: false, name: "SRV-Upd89", domain: "srv-upd89", ip: "10.83.0.7", id: id,
            config: TunnelConfigWithInlineKey(OpenSshKey), status: 4);

        Assert.Equal(InlineKeyMessage, inline.Message);
        Assert.Equal(OpenSshKey2, (await FetchRow("SRV-Upd89")).Config!.SshConfig!.PrivateKey);
    }

    // --- the files behind the rows (Docs/20 D7–D10) ---

    [Fact]
    public async Task TheSeededLegacyRow_IsMigratedToFilesAtStartup_AndItsColumnCleared()
    {
        await Login("admin", "admin");

        var seeded = await FetchRow(ScenarioName);

        // the plaintext column of init.sql went through the one-time sweep of Docs/20 D10
        Assert.Null(await LegacyColumnAsync(seeded.Id));
        Assert.True(File.Exists(ConfigFile(seeded.Id)), "the config file is named after the row's id");
        Assert.False(File.Exists(KeyFile(seeded.Id)), "the seeded config carries no key: no key file");
        Assert.Equal("admin", seeded.Config!.SshConfig!.Username);

        // the sweep is idempotent: a second run changes nothing
        var text = File.ReadAllText(ConfigFile(seeded.Id));

        await RunMigrationAsync(ServiceProvider);

        Assert.Equal(text, File.ReadAllText(ConfigFile(seeded.Id)));
        Assert.Empty(Directory.GetFiles(factory.ConfigDirectory, "*.tmp"));
    }

    [Fact]
    public async Task ATunnelRow_KeepsItsKeyInItsOwnFile_AndNeverInTheConfig()
    {
        await Login("admin", "admin");

        await SaveServer(create: true, name: "SRV-Files90", domain: "files90", ip: "10.84.0.1",
            config: TunnelConfig(), ssh_key: OpenSshKey);

        var id = (await FetchRow("SRV-Files90")).Id;
        var config_text = File.ReadAllText(ConfigFile(id));

        // indented, hand-editable, in the camel case of the config modal, without the key
        Assert.Contains("\"transport\": \"SshTunnel\"", config_text);
        Assert.Contains("\"hostKeySha256\": \"SHA256:AAAA", config_text);
        Assert.DoesNotContain("privateKey", config_text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OpenSshKey, config_text);
        Assert.Equal(OpenSshKey, File.ReadAllText(KeyFile(id)));

        // set-ssh-key replaces the key file; the key channel never touches the config file
        await SetServerSshKey(id, OpenSshKey2);

        Assert.Equal(OpenSshKey2, File.ReadAllText(KeyFile(id)));
        Assert.Equal(config_text, File.ReadAllText(ConfigFile(id)));

        // and a config save leaves the key file alone
        await SetServerConfig(id, TunnelConfig());

        Assert.Equal(OpenSshKey2, File.ReadAllText(KeyFile(id)));

        Assert.Empty(Directory.GetFiles(factory.ConfigDirectory, "*.tmp"));
    }

    [Fact]
    public async Task AProtectedLegacyRow_OfThePreviousRelease_IsDecryptedByTheSweep()
    {
        await Login("admin", "admin");

        await SaveServer(create: true, name: "SRV-Legacy93", domain: "legacy93", ip: "10.84.0.4",
            config: TunnelConfig(), ssh_key: OpenSshKey);

        var id = (await FetchRow("SRV-Legacy93")).Id;

        // a row of the previous release: files nowhere, the config only in the column
        File.Delete(ConfigFile(id));
        File.Delete(KeyFile(id));

        // what the previous release left in the column: its protected blob, made with this host's real keys
        var json = JsonSerializer.Serialize(new ServerConfiguration
        {
            Transport = ServerTransport.SshTunnel,
            SshConfig = new SshConfig { Username = "legacy", Port = 22, PrivateKey = OpenSshKey2, HostKeySha256 = PinnedKey },
            WebApiConfig = new WebApiConfig { HostName = "127.0.0.1", Port = 8728, Username = "admin", Password = "legacy-api" },
        });
        var blob = ProtectWithWiredDelegate(json);

        using (var scope = ServiceProvider.CreateScope())
        {
            var connection = scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;

            await connection.ExecuteAsync("update Server set Config = @blob where Id = @id", new { blob, id });
        }

        Assert.Equal(blob, await LegacyColumnAsync(id));

        // the sweep, repeated until it observed the wired delegate (a parallel test class swaps the statics)
        for (var attempt = 0; attempt < 100 && await LegacyColumnAsync(id) != null; attempt++)
        {
            await RunMigrationAsync(ServiceProvider);
            await Task.Delay(50);
        }

        Assert.Null(await LegacyColumnAsync(id));
        // the inline key of the old blob moved to its own file
        Assert.Equal(OpenSshKey2, File.ReadAllText(KeyFile(id)));
        Assert.DoesNotContain(OpenSshKey2, File.ReadAllText(ConfigFile(id)));
        var migrated = (await FetchRow("SRV-Legacy93")).Config!;

        Assert.Equal("legacy", migrated.SshConfig!.Username);
        Assert.Equal("legacy-api", migrated.WebApiConfig!.Password);
        Assert.Equal(ServerTransport.SshTunnel, migrated.Transport);
    }

    /// <summary>A protected blob with the host's real delegate; a parallel test class swaps the statics, so retry.</summary>
    private static string ProtectWithWiredDelegate(string json)
    {
        for (var attempt = 0; ; attempt++)
        {
            var blob = ServerConfigProtection.Protect(json);

            if (ServerConfigProtection.IsProtected(blob) || attempt >= 100) return blob;

            Thread.Sleep(50);
        }
    }

    [Fact]
    public async Task AHandEditedConfigFile_IsReadByTheNextRequest_TheCacheFollowsTheFile()
    {
        await Login("admin", "admin");

        await SaveServer(create: true, name: "SRV-Hand91", domain: "hand91", ip: "10.84.0.2",
            config: new { sshConfig = new { username = "root", password = "ssh-secret", port = 22 }, webApiConfig = WebApi("api-secret") });

        var id = (await FetchRow("SRV-Hand91")).Id;

        Assert.Equal(22, (await FetchRow("SRV-Hand91")).Config!.SshConfig!.Port);

        // a hand edit in another casing and shape, written while the host runs
        await File.WriteAllTextAsync(ConfigFile(id),
            "{\"sshconfig\": {\"username\": \"root\", \"password\": \"hand-edited\", \"PORT\": 2222}, " +
            "\"webapiconfig\": {\"hostname\": \"192.168.56.12\", \"port\": 8728, \"username\": \"admin\", \"password\": \"api-secret\"}}");

        // the cache is keyed by (write time, length): both changed, the next read sees the edit
        var edited = (await FetchRow("SRV-Hand91")).Config!;

        Assert.Equal(2222, edited.SshConfig!.Port);
        Assert.Equal("hand-edited", edited.SshConfig.Password);
    }

    [Fact]
    public async Task AConfigDeletedByHand_ReadsAsNoConfig_AndIsReenteredThroughTheModal()
    {
        await Login("admin", "admin");

        await CreateTunnelRowAsync("SRV-Gone92", "10.84.0.3", "api-secret");

        var id = (await FetchRow("SRV-Gone92")).Id;

        Assert.True((await ServerConfig(id)).GetProperty("hasConfig").GetBoolean());

        File.Delete(ConfigFile(id));

        // the list and the modal agree: no config, the key file is still there on its own
        var row = Assert.Single(await ServerList(), r => r["name"] == "SRV-Gone92");

        Assert.Equal("False", row["hasConfig"]);
        Assert.Equal("Direct", row["transport"]); // a row without a config reads as Direct

        var data = await ServerConfig(id);

        Assert.False(data.GetProperty("hasConfig").GetBoolean());
        Assert.True(data.GetProperty("hasSshKey").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("config").ValueKind);

        // re-entering the JSON finds the uploaded key where it was: the save passes without a new upload
        await SetServerConfig(id, TunnelConfig());

        Assert.Equal(ServerTransport.SshTunnel, (await FetchRow("SRV-Gone92")).Config!.Transport);
        Assert.Equal(OpenSshKey, File.ReadAllText(KeyFile(id)));
    }
}
