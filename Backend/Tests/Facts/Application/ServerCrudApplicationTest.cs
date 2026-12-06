using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockServerBridge;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Admin server CRUD contract (Docs/20 phase 5, D8): validation matrix
/// (ip/name/domain/capacity/max-clients/os/features/realm), the 409 duplicate
/// guard on identity fields, the masked config handling (D3: a mask keeps the
/// stored secret; D5: the private key never travels inside a config) and the
/// admin-only defense in depth. The list never carries the stored config —
/// only scalars, the has-config flag and the transport.
/// </summary>
public class ServerCrudApplicationTest : UnitLevelServiceInitializer
{
    private const long OnePebibyte = 1L << 50;

    private const string PinnedKey = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static SaveServerModel Model(
        int id = 0,
        string ip = "10.20.30.40",
        string name = "SRV-Unit01",
        string domain = "unit01",
        int realm_id = 5,
        long capacity_bytes = 1_073_741_824,
        int? max_clients = null,
        OperatingSystem os = OperatingSystem.Mikrotik,
        ServerFeature features = ServerFeature.UserManager | ServerFeature.V2ray,
        ServerConfiguration? config = null,
        string? ssh_key = null)
    {
        return new SaveServerModel
        {
            Id = id,
            RealmId = realm_id,
            IpAddress = ip,
            Name = name,
            DomainName = domain,
            CapacityBytes = capacity_bytes,
            MaxClients = max_clients,
            OsType = os,
            Features = features,
            Config = config,
            SshKey = ssh_key,
        };
    }

    [Fact]
    public async Task GetList_AdminOnly_MapsScalarsWithoutConfig()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        // defense in depth behind the Admin policy: a plain user is refused
        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.GetList()))
            .HttpCode.Should().Be(403);

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var list = (await application.GetList()).Data!;

        Assert.Equal(server_moq.Data.Count, list.Count);

        var row = Assert.Single(list, r => r.Name == "Server1");

        Assert.Equal("192.168.125.11", row.IpAddress);
        Assert.Equal(1, row.RealmId);
        Assert.Equal("Realm-LO-1", row.Realm);
        Assert.False(row.HasConfig); // the fixture rows carry no config
        Assert.Equal(ServerTransport.Direct, row.Transport); // and no transport either: the default
        Assert.Equal(server_moq.Data[1].Features, row.Features);
        Assert.Null(row.MaxClients); // fixture rows run with the count gate off
    }

    [Fact]
    public async Task GetList_CarriesTheTransportNameOfTheStoredConfig()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        await application.Create(Model(name: "SRV-ListTunnel", domain: "listtunnel", ip: "10.91.0.1",
            features: ServerFeature.Xui | ServerFeature.V2ray, config: ChannelConfig(tunnel: true, port: 2053), ssh_key: OpenSshKey));
        await application.Create(Model(name: "SRV-ListDirect", domain: "listdirect", ip: "10.91.0.2",
            features: ServerFeature.Xui | ServerFeature.V2ray, config: ChannelConfig()));

        var list = (await application.GetList()).Data!;

        // the transport lives inside the config blob the list never carries: it goes out as its name
        list.Single(row => row.Name == "SRV-ListTunnel").Transport.Should().Be(ServerTransport.SshTunnel);
        list.Single(row => row.Name == "SRV-ListDirect").Transport.Should().Be(ServerTransport.Direct);

        var json = JsonSerializer.Serialize(list);

        json.Should().Contain("\"Transport\":\"SshTunnel\"").And.Contain("\"Transport\":\"Direct\"");
        json.Should().NotContain("ssh-secret").And.NotContain("api-secret").And.NotContain("key-secret").And.NotContain(OpenSshKey);
    }

    [Fact]
    public async Task Create_ValidationMatrix()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(ip: "not-an-ip")));
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(ip: "2001:db8::1"))); // IPv6 exceeds varchar(15)
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(name: "")));
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(name: new string('n', 16))));
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(domain: new string('d', 256))));
        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(capacity_bytes: 0))))
            .UserMessage.Should().Contain("ظرفیت ترافیک سرور نامعتبر");
        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(capacity_bytes: OnePebibyte + 1))))
            .UserMessage.Should().Contain("ظرفیت ترافیک سرور بیش از حد بزرگ"); // Docs/24 D4 unit guard
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(max_clients: 0))); // T4: null allowed, 0 is not
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(os: (OperatingSystem)99)));
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(features: 0)));
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(features: unchecked((ServerFeature)0x8000_0000))));
        await Assert.ThrowsAsync<UserException>(() => application.Create(Model(realm_id: 999)));

        // happy path: created active with the config stored (protected or not,
        // the round-trip through the Config property must restore the payload)
        var config = new ServerConfiguration
        {
            SshConfig = new SshConfig { Username = "root", Password = "unit-secret", Port = 2222 },
            WebApiConfig = new WebApiConfig { HostName = "192.168.125.50", Username = "admin", Password = "api-secret" },
        };

        await application.Create(Model(name: "SRV-Ok01", domain: "ok01", config: config));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Ok01");

        Assert.True(created.IsActive);
        Assert.Equal(5, created.RealmId);
        Assert.True(Store(scope).Exists(created.Id));
        Assert.Equal("unit-secret", (await StoredAsync(scope, created.Id))!.SshConfig!.Password);
        Assert.Equal(1_073_741_824, created.CapacityBytes);
    }

    [Fact]
    public async Task Create_DirectWithoutKeyAndPin_IsStillAccepted()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        await application.Create(Model(name: "SRV-Direct1", domain: "direct1", ip: "10.90.0.1", config: ChannelConfig()));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Direct1");

        Assert.Equal(ServerTransport.Direct, (await StoredAsync(scope, created.Id))!.Transport);
        Assert.Null((await StoredAsync(scope, created.Id)).SshConfig!.PrivateKey);
        Assert.Null((await StoredAsync(scope, created.Id)).SshConfig.HostKeySha256);
        (await StoredAsync(scope, created.Id)).Transport.Should().Be(ServerTransport.Direct);
    }

    [Theory]
    [InlineData("username")]
    [InlineData("ssh-config")]
    [InlineData("key-missing")]
    [InlineData("key-rsa")]
    [InlineData("key-pkcs8")]
    [InlineData("pin-empty")]
    [InlineData("pin-short")]
    [InlineData("pin-prefix")]
    public async Task Create_TunnelWithoutASshLegToAuthenticateAndPin_IsRejected(string broken)
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: true);
        var key = OpenSshKey;
        var expected = broken switch
        {
            "username" or "ssh-config" => "برای حالت تانل، کاربر SSH الزامی است!",
            "key-missing" => "برای حالت تانل، فایل کلید خصوصی SSH را آپلود کنید!",
            "pin-empty" or "pin-short" or "pin-prefix" => "کلید میزبان (host key) ثبت نشده یا نامعتبر است!",
            _ => "کلید خصوصی SSH معتبر نیست!",
        };

        switch (broken)
        {
            case "username": config.SshConfig!.Username = " "; break;
            case "ssh-config": config.SshConfig = null; break;
            case "key-missing": key = null; break;
            case "key-rsa": key = "-----BEGIN RSA PRIVATE KEY-----\nMIIB\n-----END RSA PRIVATE KEY-----"; break;
            case "key-pkcs8": key = "-----BEGIN PRIVATE KEY-----\nMIIB\n-----END PRIVATE KEY-----"; break;
            case "pin-empty": config.SshConfig!.HostKeySha256 = null; break;
            case "pin-short": config.SshConfig!.HostKeySha256 = "SHA256:short"; break;
            case "pin-prefix": config.SshConfig!.HostKeySha256 = "AAAAB3NzaC1yc2E"; break;
        }

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(config: config, ssh_key: key))))
            .UserMessage.Should().Be(expected);
    }

    [Fact]
    public async Task Create_TunnelWithTheUploadedKey_PassesTheTunnelRules()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        // the key beside the config, never inside it (Docs/20 D5)
        await application.Create(Model(name: "SRV-TunnelKey", domain: "tunnelkey", ip: "10.90.0.5",
            features: ServerFeature.Xui | ServerFeature.V2ray, config: ChannelConfig(tunnel: true, port: 2053), ssh_key: OpenSshKey));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-TunnelKey");

        (await StoredAsync(scope, created.Id))!.Transport.Should().Be(ServerTransport.SshTunnel);
        (await StoredAsync(scope, created.Id)).SshConfig!.PrivateKey.Should().Be(OpenSshKey);
    }

    [Fact]
    public async Task Create_WithAnInlineKeyInTheConfig_IsRefused_AndNothingIsStored()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: true, port: 2053);
        config.SshConfig!.PrivateKey = OpenSshKey;

        var before = server_moq.Data.Count;

        var error = await Assert.ThrowsAsync<UserException>(() => application.Create(
            Model(name: "SRV-Inline", domain: "inline", ip: "10.90.0.6", config: config, ssh_key: OpenSshKey)));

        error.UserMessage.Should().Be("کلید خصوصی SSH فقط با آپلود فایل ثبت می‌شود؛ داخل کانفیگ پذیرفته نمی‌شود!");
        error.HttpCode.Should().Be(400);
        server_moq.Data.Count.Should().Be(before);
    }

    [Fact]
    public async Task Create_AKeyBesideNoConfig_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(name: "SRV-KeyOnly", domain: "keyonly", ip: "10.90.0.7", ssh_key: OpenSshKey))))
            .UserMessage.Should().Be("کانفیگ ارسالی الزامی است!");

        Assert.DoesNotContain(server_moq.Data.Values, server => server.Name == "SRV-KeyOnly");
    }

    [Fact]
    public async Task Create_WithAMaskedSecret_StoresNull()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        // nothing is stored yet: a mask has nothing to keep (Docs/20 D3) — a NAS
        // row, whose channel rules ask for no credential
        var config = ChannelConfig();
        config.SshConfig!.Password = ServerConfigMask.Secret;
        config.WebApiConfig!.Password = ServerConfigMask.Secret;

        await application.Create(Model(name: "SRV-Masked", domain: "masked", ip: "10.90.0.8", config: config,
            features: ServerFeature.Nas | ServerFeature.Ovpn));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Masked");

        (await StoredAsync(scope, created.Id))!.SshConfig!.Password.Should().BeNull();
        (await StoredAsync(scope, created.Id)).WebApiConfig!.Password.Should().BeNull();
        (await StoredAsync(scope, created.Id))!.SshConfig!.Password.Should().NotBe(ServerConfigMask.Secret, "the sentinel is never stored");
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 70000)]
    [InlineData(false, 0)]
    [InlineData(false, 70000)]
    public async Task Create_SshPortOutOfRange_IsRejectedOnBothTransports(bool tunnel, int port)
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel);
        config.SshConfig!.Port = port;

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(config: config, ssh_key: Key(tunnel)))))
            .UserMessage.Should().Be("پورت SSH نامعتبر است!");
    }

    [Fact]
    public async Task Create_XuiServerWithoutAWebConfiguration_IsRejectedOnTheDirectTransportToo()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: false);
        config.WebApiConfig = null;

        (await Assert.ThrowsAsync<UserException>(() => application.Create(
                Model(config: config, features: ServerFeature.Xui | ServerFeature.V2ray))))
            .UserMessage.Should().Be("برای سرور x-ui پیکربندی وب لازم است!");
    }

    [Theory]
    [InlineData("host")]
    [InlineData("ssl")]
    [InlineData("port")]
    public async Task Create_XuiServerInTunnelMode_NeedsAPlainTextLoopbackWebConfiguration(string broken)
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: true, port: 2053);

        switch (broken)
        {
            case "host": config.WebApiConfig!.HostName = "panel.local"; break;
            case "ssl": config.WebApiConfig!.Ssl = true; break;
            case "port": config.WebApiConfig!.Port = null; break;
        }

        (await Assert.ThrowsAsync<UserException>(() => application.Create(
                Model(config: config, features: ServerFeature.Xui | ServerFeature.V2ray, ssh_key: OpenSshKey))))
            .UserMessage.Should().Be("در حالت تانل، آدرس پنل x-ui باید `127.0.0.1` با پورت مشخص و بدون SSL باشد!");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_RouterInTunnelMode_NeedsALoopbackServiceAddress(bool with_web_config)
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: true, port: 8728);

        // with the web block present but without a port, or without the block at all
        config.WebApiConfig!.Port = with_web_config ? null : 8728;

        if (!with_web_config) config.WebApiConfig = null;

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(config: config, ssh_key: OpenSshKey))))
            .UserMessage.Should().Be("در حالت تانل، آدرس سرویس باید `127.0.0.1` با پورت مشخص باشد!");
    }

    [Theory]
    [InlineData(false, "username")]
    [InlineData(false, "password")]
    [InlineData(true, "username")]
    [InlineData(true, "password")]
    public async Task Create_XuiServerWithoutPanelCredentials_IsRejectedOnBothTransports(bool tunnel, string missing)
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel, port: 2053);

        if (missing == "username") config.WebApiConfig!.Username = " ";
        else config.WebApiConfig!.Password = null;

        (await Assert.ThrowsAsync<UserException>(() => application.Create(
                Model(config: config, features: ServerFeature.Xui | ServerFeature.V2ray, ssh_key: Key(tunnel)))))
            .UserMessage.Should().Be("برای سرور x-ui اعتبار پنل لازم است!");
    }

    [Theory]
    [InlineData("username")]
    [InlineData("password")]
    [InlineData("config")]
    public async Task Create_UserManagerServerWithoutApiCredentials_IsRejected(string missing)
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: false);

        switch (missing)
        {
            case "username": config.WebApiConfig!.Username = " "; break;
            case "password": config.WebApiConfig!.Password = null; break;
            case "config": config.WebApiConfig = null; break;
        }

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(config: config))))
            .UserMessage.Should().Be("برای User Manager اعتبار API لازم است!");
    }

    [Theory]
    [InlineData("  SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=  ")]
    [InlineData("SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Create_HostKeyPinAndKeyAreNormalizedBeforeTheyAreStored(string pasted)
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: true, port: 2053);

        config.SshConfig!.HostKeySha256 = pasted;
        config.SshConfig.Username = " panel ";

        await application.Create(Model(name: "SRV-Tunnel1", domain: "tunnel1", ip: "10.90.0.2", config: config,
            features: ServerFeature.Xui | ServerFeature.V2ray, ssh_key: "  \n" + OpenSshKey + "\n  "));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Tunnel1");

        (await StoredAsync(scope, created.Id))!.SshConfig!.HostKeySha256.Should().Be("SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        (await StoredAsync(scope, created.Id)).SshConfig.PrivateKey.Should().Be(OpenSshKey);
        (await StoredAsync(scope, created.Id)).SshConfig.Username.Should().Be("panel");
        (await StoredAsync(scope, created.Id)).Transport.Should().Be(ServerTransport.SshTunnel, "the round-trip through the stored config keeps the transport");

        // the stored JSON names the transport instead of a number: a row stays readable across a renumbering
        var plaintext = JsonSerializer.Serialize(await StoredAsync(scope, created.Id));

        plaintext.Should().Contain("\"Transport\":\"SshTunnel\"");
        JsonSerializer.Deserialize<ServerConfiguration>(plaintext)!.Transport.Should().Be(ServerTransport.SshTunnel);
        plaintext.Should().Contain("\"HostKeySha256\":\"SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"");
    }

    [Fact]
    public async Task Create_TunnelServerWithoutARadiusFeature_NeedsNoServiceAddress()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        // a NAS reached over SSH for its scripts or OpenVPN files has no management service to forward to
        var config = ChannelConfig(tunnel: true, port: null);

        await application.Create(Model(name: "SRV-NasTunnel", domain: "nastunnel", ip: "10.90.0.4", config: config,
            features: ServerFeature.Nas | ServerFeature.Ovpn, ssh_key: OpenSshKey));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-NasTunnel");

        Assert.Equal(ServerTransport.SshTunnel, (await StoredAsync(scope, created.Id))!.Transport);
        Assert.Null((await StoredAsync(scope, created.Id)).WebApiConfig);
    }

    [Fact]
    public async Task Update_AppliesTheSameChannelRules()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        await application.Create(Model(name: "SRV-Rule1", domain: "rule1", ip: "10.90.0.3", config: ChannelConfig()));

        var id = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Rule1").Id;

        var config = ChannelConfig(tunnel: true, port: 2053);

        config.SshConfig!.HostKeySha256 = null;

        (await Assert.ThrowsAsync<UserException>(() => application.Update(Model(id: id, config: config, ssh_key: OpenSshKey))))
            .UserMessage.Should().Be("کلید میزبان (host key) ثبت نشده یا نامعتبر است!");
    }

    // --- the config modal: masked read, merge on the mask (Docs/20 D3) ---

    [Fact]
    public async Task GetConfig_IsAdminOnly_AndReturnsTheMaskedConfig()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        await InjectAdminAsync(scope);

        var id = await CreateTunnelRowAsync(scope);

        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.GetConfig(1)))
            .HttpCode.Should().Be(403);

        await InjectAdminAsync(scope);

        var model = (await application.GetConfig(id)).Data!;

        model.HasConfig.Should().BeTrue();
        model.HasSshKey.Should().BeTrue("the stored key is reported, never returned");

        // the API serializer writes the bullet raw; the default encoder escapes it
        var json = JsonSerializer.Serialize(model, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        json.Should().NotContain("ssh-secret").And.NotContain("api-secret").And.NotContain("key-secret").And.NotContain(OpenSshKey);
        json.Should().NotContain("privateKey").And.NotContain("PrivateKey");
        json.Should().Contain("\"Password\":\"" + ServerConfigMask.Secret + "\"");
        json.Should().Contain("\"PassPhrase\":\"" + ServerConfigMask.Secret + "\"");
        json.Should().Contain("\"HostKeySha256\":\"" + PinnedKey + "\"", "the pin is not a secret: the test report shows it too");
        json.Should().Contain("\"Username\":\"panel\"").And.Contain("\"Port\":2053");
        json.Should().Contain("\"Transport\":\"SshTunnel\"");

        // guards: invalid id, unknown row
        (await Assert.ThrowsAsync<UserException>(() => application.GetConfig(0))).UserMessage.Should().Be("شناسه سرور نامعتبر است!");
        (await Assert.ThrowsAsync<UserException>(() => application.GetConfig(999_999))).UserMessage.Should().Be("سرور پیدا نشد!");
    }

    [Fact]
    public async Task GetConfig_RowWithoutConfig_ReportsNone()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var model = (await application.GetConfig(1)).Data!; // fixture row 1 carries no config

        model.HasConfig.Should().BeFalse();
        model.HasSshKey.Should().BeFalse();
        model.Config.Should().BeNull();
    }

    [Fact]
    public async Task SetConfig_KeepsMaskedSecretsAndTheStoredKey_ReplacesTheRest()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        // what the admin sees, with one change and two untouched masks
        var sent = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        sent.WebApiConfig!.Port = 8443;
        sent.WebApiConfig.Password = ServerConfigMask.Secret;
        sent.SshConfig!.Password = ServerConfigMask.Secret;
        sent.SshConfig.PassPhrase = ServerConfigMask.Secret;

        (await application.SetConfig(new SetServerConfigModel { Id = id, Config = sent })).Message.Should().Be("کانفیگ سرور ذخیره شد.");

        var stored = (await StoredAsync(scope, id))!;

        stored.WebApiConfig!.Port.Should().Be(8443);
        stored.WebApiConfig.Password.Should().Be("api-secret", "an untouched mask keeps the stored secret");
        stored.SshConfig!.Password.Should().Be("", "even an empty stored secret is kept");
        stored.SshConfig.PassPhrase.Should().Be("key-secret");
        stored.SshConfig.PrivateKey.Should().Be(OpenSshKey, "the stored key is carried over: the config modal never touches it");
        stored.SshConfig.HostKeySha256.Should().Be(PinnedKey);
        stored.Transport.Should().Be(ServerTransport.SshTunnel);

        (await StoredAsync(scope, id))!.SshConfig!.Password.Should().NotBe(ServerConfigMask.Secret, "the sentinel is never stored");
    }

    [Fact]
    public async Task SetConfig_EachSecretKeepsReplacesOrClearsOnItsOwn()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var config = ChannelConfig(tunnel: true, port: 2053);
        config.DataBaseInfo = new DataBaseInfo { Type = "mysql", ConnectionString = "server=db;pwd=db-secret" };

        await application.Create(Model(name: "SRV-Fields", domain: "fields", ip: "10.94.0.1",
            features: ServerFeature.Xui | ServerFeature.V2ray, config: config, ssh_key: OpenSshKey));

        var id = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Fields").Id;

        // per field: keep the ssh password, replace the pass phrase and the api password, clear the connection string
        var sent = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        sent.SshConfig!.PassPhrase = "rotated-phrase";
        sent.WebApiConfig!.Password = "rotated-api";
        sent.DataBaseInfo!.ConnectionString = null;

        await application.SetConfig(new SetServerConfigModel { Id = id, Config = sent });

        var stored = (await StoredAsync(scope, id))!;

        stored.SshConfig!.Password.Should().Be("", "an untouched mask keeps the stored value");
        stored.SshConfig.PassPhrase.Should().Be("rotated-phrase");
        stored.WebApiConfig!.Password.Should().Be("rotated-api");
        stored.DataBaseInfo!.ConnectionString.Should().BeNull("a removed key clears the secret");

        // the whole block removed: its secrets go with it, the others stay
        sent.SshConfig = null;
        sent.WebApiConfig.Password = ServerConfigMask.Secret;

        // a tunnel row without an SSH leg is refused by the channel rules on the merged config
        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = id, Config = sent })))
            .UserMessage.Should().Be("برای حالت تانل، کاربر SSH الزامی است!");
    }

    [Fact]
    public async Task SetConfig_SwitchesToDirect_AndLeavesTheStoredKeyAlone()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        // the masked read never showed the key: a config saved without it does not remove it
        var sent = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        sent.Transport = ServerTransport.Direct;
        sent.WebApiConfig!.HostName = "192.168.125.50";
        sent.SshConfig!.HostKeySha256 = null;

        await application.SetConfig(new SetServerConfigModel { Id = id, Config = sent });

        var stored = (await StoredAsync(scope, id))!;

        stored.Transport.Should().Be(ServerTransport.Direct);
        stored.SshConfig!.PrivateKey.Should().Be(OpenSshKey, "unused on Direct, but kept until it is removed through set-ssh-key");
        (await application.GetList()).Data!.Single(row => row.Id == id).Transport.Should().Be(ServerTransport.Direct);
    }

    [Fact]
    public async Task SetConfig_SwitchingToTunnelWithoutAStoredKey_AsksForTheUpload()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        await application.Create(Model(name: "SRV-ToTunnel", domain: "totunnel", ip: "10.92.0.1", config: ChannelConfig()));

        var id = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-ToTunnel").Id;

        var config = ChannelConfig(tunnel: true, port: 2053);

        config.SshConfig!.Password = null; // a tunnel row carries no SSH password

        // 1. saving the tunnel JSON first: no key anywhere → the upload is requested
        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = id, Config = config })))
            .UserMessage.Should().Be("برای حالت تانل، فایل کلید خصوصی SSH را آپلود کنید!");

        (await StoredAsync(scope, id))!.Transport.Should().Be(ServerTransport.Direct, "a refused save changes nothing");

        // 2. upload the key first → the same save passes (the modal flow: the key row uploads immediately)
        await application.SetSshKey(new SetServerSshKeyModel { Id = id, PrivateKey = OpenSshKey });

        await application.SetConfig(new SetServerConfigModel { Id = id, Config = config });

        (await StoredAsync(scope, id))!.Transport.Should().Be(ServerTransport.SshTunnel);
        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().Be(OpenSshKey);
    }

    [Fact]
    public async Task SetConfig_RunsTheChannelRulesOnTheMergedConfig()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);
        var before = await StoredAsync(scope, id);

        // the row is an x-ui tunnel row: its panel address must stay the loopback one
        var moved = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        moved.WebApiConfig!.HostName = "panel.local";

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = id, Config = moved })))
            .UserMessage.Should().Be("در حالت تانل، آدرس پنل x-ui باید `127.0.0.1` با پورت مشخص و بدون SSL باشد!");

        // a cleared panel password is caught by the x-ui credential rule, not silently saved
        var cleared = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        cleared.WebApiConfig!.Password = null;

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = id, Config = cleared })))
            .UserMessage.Should().Be("برای سرور x-ui اعتبار پنل لازم است!");

        (await StoredAsync(scope, id)).Should().BeEquivalentTo(before, "a refused save leaves the stored config untouched");
    }

    [Fact]
    public async Task SetConfig_WithAnInlineKey_IsRefused_AndNothingChanges()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);
        var before = await StoredAsync(scope, id);

        var sent = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        sent.SshConfig!.PrivateKey = TunnelFacts.OtherKeyText;
        sent.WebApiConfig!.Port = 9999;

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = id, Config = sent })))
            .UserMessage.Should().Be("کلید خصوصی SSH فقط با آپلود فایل ثبت می‌شود؛ داخل کانفیگ پذیرفته نمی‌شود!");

        (await StoredAsync(scope, id)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task SetConfig_Guards_NoConfig_BadId_UnknownRow_NonAdmin()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = 1, Config = ChannelConfig() })))
            .HttpCode.Should().Be(403);

        await InjectAdminAsync(scope);

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = 1 })))
            .UserMessage.Should().Be("کانفیگ ارسالی الزامی است!");

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = 0, Config = ChannelConfig() })))
            .UserMessage.Should().Be("شناسه سرور نامعتبر است!");

        (await Assert.ThrowsAsync<UserException>(() => application.SetConfig(new SetServerConfigModel { Id = 999_999, Config = ChannelConfig() })))
            .UserMessage.Should().Be("سرور پیدا نشد!");
    }

    [Fact]
    public async Task SetConfig_OnAConfigLessRow_IsAPlainSet()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        // fixture row 1 carries no config: masks (if any) become null, the rest is stored as sent
        var config = ChannelConfig(tunnel: true, port: 2053);

        config.SshConfig!.Password = ServerConfigMask.Secret;
        config.SshConfig.HostKeySha256 = "  " + PinnedKey + "= ";

        await application.SetSshKey(new SetServerSshKeyModel { Id = 1, PrivateKey = OpenSshKey });
        await application.SetConfig(new SetServerConfigModel { Id = 1, Config = config });

        var stored = (await StoredAsync(scope, 1))!;

        stored.Transport.Should().Be(ServerTransport.SshTunnel);
        stored.SshConfig!.Password.Should().BeNull("nothing was stored to keep");
        stored.SshConfig.PrivateKey.Should().Be(OpenSshKey);
        stored.SshConfig.HostKeySha256.Should().Be(PinnedKey, "the pin is normalized on set-config as on create/update");

        var model = (await application.GetConfig(1)).Data!;

        model.HasConfig.Should().BeTrue();
        model.HasSshKey.Should().BeTrue();
    }

    // --- the key channel: set-ssh-key (Docs/20 D5) ---

    [Fact]
    public async Task SetSshKey_StoresATrimmedValidKey_AndReplacesIt()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);
        var before = (await StoredAsync(scope, id))!;

        (await application.SetSshKey(new SetServerSshKeyModel { Id = id, PrivateKey = "  \n" + TunnelFacts.OtherKeyText + "\n  " }))
            .Message.Should().Be("کلید خصوصی SSH ذخیره شد.");

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().Be(TunnelFacts.OtherKeyText);

        // everything else of the config is left as it was
        (await StoredAsync(scope, id))!.SshConfig!.Password.Should().Be(before.SshConfig!.Password);
        (await StoredAsync(scope, id))!.WebApiConfig!.Password.Should().Be(before.WebApiConfig!.Password);
        (await StoredAsync(scope, id))!.SshConfig!.HostKeySha256.Should().Be(before.SshConfig.HostKeySha256);
    }

    [Theory]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIB\n-----END RSA PRIVATE KEY-----", "کلید خصوصی SSH معتبر نیست!")]
    [InlineData("not a key", "کلید خصوصی SSH معتبر نیست!")]
    public async Task SetSshKey_NonOpenSshText_IsRefused(string key, string expected)
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        (await Assert.ThrowsAsync<UserException>(() => application.SetSshKey(new SetServerSshKeyModel { Id = id, PrivateKey = key })))
            .UserMessage.Should().Be(expected);

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().Be(OpenSshKey, "the stored key is untouched");
    }

    [Fact]
    public async Task SetSshKey_OversizedKey_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        (await Assert.ThrowsAsync<UserException>(() => application.SetSshKey(new SetServerSshKeyModel
        {
            Id = id,
            PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----\n" + new string('x', SshTunnelConfig.MaxKeyBytes) + "\n-----END OPENSSH PRIVATE KEY-----",
        }))).UserMessage.Should().Be("حجم فایل کلید بیش از حد مجاز است!");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n")]
    public async Task SetSshKey_BlankOnADirectRow_RemovesTheKey(string? blank)
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        // switch to Direct first: the key stays stored but unused
        var direct = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        direct.Transport = ServerTransport.Direct;
        direct.WebApiConfig!.HostName = "192.168.125.50";
        direct.SshConfig!.HostKeySha256 = null;

        await application.SetConfig(new SetServerConfigModel { Id = id, Config = direct });

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().Be(OpenSshKey);

        (await application.SetSshKey(new SetServerSshKeyModel { Id = id, PrivateKey = blank }))
            .Message.Should().Be("کلید خصوصی SSH حذف شد.");

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().BeNull();
        (await application.GetConfig(id)).Data!.HasSshKey.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task SetSshKey_BlankOnATunnelRow_IsRefused(string? blank)
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        (await Assert.ThrowsAsync<UserException>(() => application.SetSshKey(new SetServerSshKeyModel { Id = id, PrivateKey = blank })))
            .UserMessage.Should().Be("سرور در حالت تانل بدون کلید خصوصی نمی‌ماند؛ ابتدا نحوه‌ی اتصال را تغییر دهید!");

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().Be(OpenSshKey);
    }

    [Fact]
    public async Task SetSshKey_Guards_BadId_UnknownRow_NonAdmin()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.SetSshKey(new SetServerSshKeyModel { Id = 1, PrivateKey = OpenSshKey })))
            .HttpCode.Should().Be(403);

        await InjectAdminAsync(scope);

        (await Assert.ThrowsAsync<UserException>(() => application.SetSshKey(new SetServerSshKeyModel { Id = 0, PrivateKey = OpenSshKey })))
            .UserMessage.Should().Be("شناسه سرور نامعتبر است!");

        (await Assert.ThrowsAsync<UserException>(() => application.SetSshKey(new SetServerSshKeyModel { Id = 999_999, PrivateKey = OpenSshKey })))
            .UserMessage.Should().Be("سرور پیدا نشد!");
    }

    // --- create / update with the key channel and the mask ---

    [Fact]
    public async Task Update_WithAMaskedConfig_KeepsTheStoredSecretsAndKey()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        var sent = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        sent.WebApiConfig!.Port = 2054;

        await application.Update(Model(id: id, name: "SRV-TunnelRow", domain: "tunnelrow", ip: "10.93.0.1",
            features: ServerFeature.Xui | ServerFeature.V2ray, config: sent));

        var stored = (await StoredAsync(scope, id))!;

        stored.WebApiConfig!.Port.Should().Be(2054);
        stored.WebApiConfig.Password.Should().Be("api-secret");
        stored.SshConfig!.PassPhrase.Should().Be("key-secret");
        stored.SshConfig.PrivateKey.Should().Be(OpenSshKey, "no key sent: the stored one is kept");
    }

    [Fact]
    public async Task Update_WithSshKey_ReplacesTheStoredKey_AndABlankOneRemovesItOnADirectRow()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);

        var sent = ServerConfigMask.Mask((await StoredAsync(scope, id))!);

        await application.Update(Model(id: id, name: "SRV-TunnelRow", domain: "tunnelrow", ip: "10.93.0.1",
            features: ServerFeature.Xui | ServerFeature.V2ray, config: sent, ssh_key: TunnelFacts.OtherKeyText));

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().Be(TunnelFacts.OtherKeyText);

        // a key beside no config is refused (the key lives in the config of this release)
        (await Assert.ThrowsAsync<UserException>(() => application.Update(Model(
            id: id, name: "SRV-TunnelRow", domain: "tunnelrow", ip: "10.93.0.1", ssh_key: OpenSshKey))))
            .UserMessage.Should().Be("کانفیگ ارسالی الزامی است!");

        // a blank key is a removal — refused while the row is a tunnel row
        (await Assert.ThrowsAsync<UserException>(() => application.Update(Model(
            id: id, name: "SRV-TunnelRow", domain: "tunnelrow", ip: "10.93.0.1", config: sent, ssh_key: "  "))))
            .UserMessage.Should().Be("برای حالت تانل، فایل کلید خصوصی SSH را آپلود کنید!");

        // on a Direct row it goes through
        sent.Transport = ServerTransport.Direct;
        sent.WebApiConfig!.HostName = "192.168.125.50";
        sent.SshConfig!.HostKeySha256 = null;

        await application.Update(Model(id: id, name: "SRV-TunnelRow", domain: "tunnelrow", ip: "10.93.0.1",
            config: sent, ssh_key: "  "));

        (await StoredAsync(scope, id))!.SshConfig!.PrivateKey.Should().BeNull();
    }

    [Fact]
    public async Task Update_WithAnInlineKey_IsRefused_AndNothingChanges()
    {
        using var scope = App.Services.CreateScope();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        var id = await CreateTunnelRowAsync(scope);
        var before = await StoredAsync(scope, id);

        var config = ChannelConfig(tunnel: true, port: 2053);
        config.SshConfig!.PrivateKey = OpenSshKey;

        (await Assert.ThrowsAsync<UserException>(() => application.Update(Model(id: id, name: "SRV-TunnelRow", domain: "tunnelrow", ip: "10.93.0.1", config: config))))
            .UserMessage.Should().Be("کلید خصوصی SSH فقط با آپلود فایل ثبت می‌شود؛ داخل کانفیگ پذیرفته نمی‌شود!");

        (await StoredAsync(scope, id)).Should().BeEquivalentTo(before);
    }

    /// <summary>The store of the unit-level host: the one place a row's config lives (Docs/20 D7).</summary>
    private static IServerConfigStore Store(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IServerConfigStore>();

    /// <summary>The stored config of a row, read the way every read path reads it (Docs/20 D12).</summary>
    private static Task<ServerConfiguration?> StoredAsync(IServiceScope scope, int id) => Store(scope).ReadAsync(id);

    private static async Task<int> CreateTunnelRowAsync(IServiceScope scope, string name = "SRV-TunnelRow", string ip = "10.93.0.1")
    {
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        await scope.ServiceProvider.GetRequiredService<IServerCrudApplication>().Create(Model(
            name: name, domain: name.ToLowerInvariant(), ip: ip,
            features: ServerFeature.Xui | ServerFeature.V2ray, config: ChannelConfig(tunnel: true, port: 2053), ssh_key: OpenSshKey));

        return Assert.Single(server_moq.Data.Values, s => s.Name == name).Id;
    }

    private static async Task InjectAdminAsync(IServiceScope scope)
    {
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        await Task.CompletedTask;
    }

    /// <summary>A config that passes every channel rule of its transport (Docs/25 §4.6); the key travels beside it.</summary>
    private static ServerConfiguration ChannelConfig(bool tunnel = false, int? port = 8728)
    {
        return new ServerConfiguration
        {
            Transport = tunnel ? ServerTransport.SshTunnel : ServerTransport.Direct,
            SshConfig = new SshConfig
            {
                Username = "panel",
                Password = tunnel ? "" : "ssh-secret",
                Port = 22,
                PassPhrase = tunnel ? "key-secret" : null,
                HostKeySha256 = tunnel ? PinnedKey : null,
            },
            WebApiConfig = port == null
                ? null
                : new WebApiConfig
                {
                    HostName = tunnel ? "127.0.0.1" : "192.168.125.50",
                    Port = port,
                    Username = "admin",
                    Password = "api-secret",
                },
        };
    }

    private static string? Key(bool tunnel) => tunnel ? OpenSshKey : null;

    private const string OpenSshKey =
        "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----";

    [Fact]
    public async Task Create_CapacityUpperBound_IsInclusive()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        // exactly 1 PiB is the last accepted value (the admin form sends GB × 1024³)
        await application.Create(Model(name: "SRV-Cap02", domain: "cap02", ip: "10.60.0.1", capacity_bytes: OnePebibyte));

        var created = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Cap02");

        Assert.Equal(OnePebibyte, created.CapacityBytes);
        Assert.Equal(OnePebibyte, (await application.GetList()).Data!.Single(row => row.Id == created.Id).CapacityBytes);
    }

    [Fact]
    public async Task Create_DuplicateIdentityFields_RejectedWith409()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        // against the seeded fixture rows (ip 192.168.125.11 / name Server1)
        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(ip: "192.168.125.11", name: "Fresh01", domain: "fresh01"))))
            .HttpCode.Should().Be(409);

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(ip: "10.0.0.9", name: "Server1", domain: "fresh02"))))
            .HttpCode.Should().Be(409);

        // within the same batch: a domain claimed moments ago
        await application.Create(Model(name: "SRV-Dup01", domain: "dup01", ip: "10.77.0.1"));

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(name: "SRV-Dup02", domain: "dup01", ip: "10.77.0.2"))))
            .HttpCode.Should().Be(409);
    }

    [Fact]
    public async Task Update_KeepAndReplaceConfig_WriteWithoutRead()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var first = ChannelConfig();
        first.SshConfig!.Password = "first";

        await application.Create(Model(name: "SRV-Upd01", domain: "upd01", ip: "10.30.0.1", config: first));

        var id = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Upd01").Id;
        var stored_config = await StoredAsync(scope, id);

        // no config sent → the stored files are carried over untouched
        await application.Update(Model(id: id, name: "SRV-Upd01B", domain: "upd01", ip: "10.30.0.1"));

        Assert.Equal("SRV-Upd01B", server_moq.Data[id].Name);
        (await StoredAsync(scope, id)).Should().BeEquivalentTo(stored_config);

        // config sent → replaced wholesale (no mask in it)
        var second = ChannelConfig();
        second.SshConfig!.Password = "second";

        await application.Update(Model(id: id, name: "SRV-Upd01B", domain: "upd01", ip: "10.30.0.1", config: second));

        Assert.Equal("second", (await StoredAsync(scope, id))!.SshConfig!.Password);

        // unknown id / missing id
        await Assert.ThrowsAsync<UserException>(() => application.Update(Model(id: 999_999, name: "Ghost", domain: "ghost", ip: "10.30.0.9")));
        await Assert.ThrowsAsync<UserException>(() => application.Update(Model(name: "NoId", domain: "noid", ip: "10.30.0.8")));

        // a conflicting rename against another row is still a 409
        (await Assert.ThrowsAsync<UserException>(() => application.Update(Model(id: id, ip: "192.168.125.11", name: "SRV-Upd01B", domain: "upd01"))))
            .HttpCode.Should().Be(409);
    }

    [Fact]
    public async Task SetActive_TogglesLifecycle()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        await application.Create(Model(name: "SRV-Act01", domain: "act01", ip: "10.40.0.1"));

        var id = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Act01").Id;

        await application.SetActive(id, false);
        Assert.False(server_moq.Data[id].IsActive);

        await application.SetActive(id, true);
        Assert.True(server_moq.Data[id].IsActive);

        await Assert.ThrowsAsync<UserException>(() => application.SetActive(999_999, false));
        await Assert.ThrowsAsync<UserException>(() => application.SetActive(0, true));

        // non-admin is refused in depth
        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.SetActive(id, false)))
            .HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task CreateAndUpdate_MaxClientsRoundTrip()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        await application.Create(Model(name: "SRV-Cap01", domain: "cap01", ip: "10.50.0.1",
            features: ServerFeature.Xui | ServerFeature.V2ray, max_clients: 5));

        var id = Assert.Single(server_moq.Data.Values, s => s.Name == "SRV-Cap01").Id;

        Assert.Equal(5, server_moq.Data[id].MaxClients);

        // a null on update clears the cap — same contract as the optional form field
        await application.Update(Model(id: id, name: "SRV-Cap01", domain: "cap01", ip: "10.50.0.1",
            features: ServerFeature.Xui | ServerFeature.V2ray));

        Assert.Null(server_moq.Data[id].MaxClients);
    }

    [Fact]
    public async Task Update_RealmMove_RefusedWhenSourceHasManagedAccount()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        // fixture server 1 sits on realm 1, which still has Active VPN accounts
        var before = server_moq.Data[1].RealmId;

        (await Assert.ThrowsAsync<UserException>(() => application.Update(Model(
                id: 1, realm_id: 5, name: "Server1", domain: "srv1.photon-bypass.com",
                ip: "192.168.125.11", features: (ServerFeature)1794, capacity_bytes: 110))))
            .UserMessage.Should().Contain("انتقال سرور");

        Assert.Equal(before, server_moq.Data[1].RealmId);
    }

    [Fact]
    public async Task Update_RealmMove_AllowedWhenOnlyDeactivatedAccountsRemain()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var accounts = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();

        foreach (var account in accounts.Data.Where(account => account.RealmId == 1))
        {
            account.Status = VpnAccountStatus.Deactivated;
        }

        await application.Update(Model(
            id: 1, realm_id: 5, name: "Server1", domain: "srv1.photon-bypass.com",
            ip: "192.168.125.11", features: (ServerFeature)1794, capacity_bytes: 110));

        Assert.Equal(5, server_moq.Data[1].RealmId);
    }

    [Fact]
    public async Task Create_MixedDataPlane_Refused()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq.Data[1].IsActive = true;

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(
                name: "SRV-Mix01", domain: "mix01", ip: "10.61.0.1", realm_id: 1,
                features: ServerFeature.Xui))))
            .UserMessage.Should().Contain("دو نوع مدیریت");

        Assert.DoesNotContain(server_moq.Data.Values, server => server.Name == "SRV-Mix01");
    }

    [Fact]
    public async Task Create_SecondServerOfTheSameKind_IsAllowed()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq.Data[1].IsActive = true;
        server_moq.Data[1].Features = ServerFeature.Xui;

        await application.Create(Model(
            name: "SRV-Xui02", domain: "xui02", ip: "10.62.0.1", realm_id: 1,
            features: ServerFeature.Xui | ServerFeature.V2ray));

        Assert.Contains(server_moq.Data.Values, server => server.Name == "SRV-Xui02");
    }

    [Fact]
    public async Task SetActive_MixedDataPlane_Refused()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        await application.Create(Model(
            name: "SRV-XuiOff", domain: "xuioff", ip: "10.63.0.1", realm_id: 5,
            features: ServerFeature.Xui));

        var xui_id = Assert.Single(server_moq.Data.Values, server => server.Name == "SRV-XuiOff").Id;

        await application.SetActive(xui_id, false);

        await application.Create(Model(
            name: "SRV-UmOn", domain: "umon", ip: "10.63.0.2", realm_id: 5));

        (await Assert.ThrowsAsync<UserException>(() => application.SetActive(xui_id, true)))
            .UserMessage.Should().Contain("دو نوع مدیریت");

        Assert.False(server_moq.Data[xui_id].IsActive);
    }

    [Fact]
    public async Task Create_TwoManagementKindsOnOneServer_Refused()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IServerCrudApplication>();

        (await Assert.ThrowsAsync<UserException>(() => application.Create(Model(
                name: "SRV-Both", domain: "both01", ip: "10.64.0.1",
                features: ServerFeature.UserManager | ServerFeature.Xui))))
            .UserMessage.Should().Contain("دو نوع مدیریت");
    }
}
