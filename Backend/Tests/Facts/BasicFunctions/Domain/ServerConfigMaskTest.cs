using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Test.Facts.BasicFunctions.Domain;

/// <summary>
/// The read-mask / write-merge rules of the server config (Docs/20 D3, D5):
/// exactly four fields are masked, the private key is never part of a config,
/// and a config written back keeps / replaces / clears each secret on its own.
/// </summary>
public class ServerConfigMaskTest
{
    private const string Key = "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----";

    private static ServerConfiguration Full() => new()
    {
        Transport = ServerTransport.SshTunnel,
        SshConfig = new SshConfig
        {
            Username = "panel",
            Password = "ssh-secret",
            Port = 2222,
            PrivateKey = Key,
            PassPhrase = "pass-phrase-secret",
            HostKeySha256 = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
        },
        WebApiConfig = new WebApiConfig
        {
            HostName = "127.0.0.1",
            Port = 2053,
            Username = "admin",
            Password = "api-secret",
            BasePath = "/panel",
            InboundId = 3,
        },
        DataBaseInfo = new DataBaseInfo { Type = "mysql", ConnectionString = "server=db;pwd=db-secret" },
    };

    [Fact]
    public void Mask_ReplacesExactlyTheFourSecrets_AndDropsTheKey()
    {
        var source = Full();

        var masked = ServerConfigMask.Mask(source);

        masked.Transport.Should().Be(ServerTransport.SshTunnel);
        masked.SshConfig!.Username.Should().Be("panel");
        masked.SshConfig.Port.Should().Be(2222);
        masked.SshConfig.HostKeySha256.Should().Be("SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        masked.SshConfig.Password.Should().Be(ServerConfigMask.Secret);
        masked.SshConfig.PassPhrase.Should().Be(ServerConfigMask.Secret);
        masked.SshConfig.PrivateKey.Should().BeNull("the key is never part of the config content");
        masked.WebApiConfig!.HostName.Should().Be("127.0.0.1");
        masked.WebApiConfig.Port.Should().Be(2053);
        masked.WebApiConfig.Username.Should().Be("admin");
        masked.WebApiConfig.BasePath.Should().Be("/panel");
        masked.WebApiConfig.InboundId.Should().Be(3);
        masked.WebApiConfig.Password.Should().Be(ServerConfigMask.Secret);
        masked.DataBaseInfo!.Type.Should().Be("mysql");
        masked.DataBaseInfo.ConnectionString.Should().Be(ServerConfigMask.Secret);

        // the source is untouched (the admin's copy is a copy)
        source.SshConfig!.Password.Should().Be("ssh-secret");
        source.SshConfig.PrivateKey.Should().Be(Key);

        var json = JsonSerializer.Serialize(masked, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        json.Should().NotContain("ssh-secret").And.NotContain("api-secret").And.NotContain("pass-phrase-secret").And.NotContain("db-secret");
        json.Should().NotContain("PrivateKey");
        json.Should().Contain("\"Password\":\"" + ServerConfigMask.Secret + "\"");
    }

    [Fact]
    public void Mask_LeavesANullSecretNull()
    {
        var masked = ServerConfigMask.Mask(new ServerConfiguration
        {
            SshConfig = new SshConfig { Username = "root" },
        });

        masked.SshConfig!.Password.Should().BeNull();
        masked.SshConfig.PassPhrase.Should().BeNull();
        masked.WebApiConfig.Should().BeNull();
        masked.DataBaseInfo.Should().BeNull();
    }

    [Fact]
    public void Contains_SeesTheSentinelInEachSecretField()
    {
        ServerConfigMask.Contains(Full()).Should().BeFalse();

        foreach (var config in new[]
                 {
                     With(c => c.SshConfig!.Password = ServerConfigMask.Secret),
                     With(c => c.SshConfig!.PassPhrase = ServerConfigMask.Secret),
                     With(c => c.WebApiConfig!.Password = ServerConfigMask.Secret),
                     With(c => c.DataBaseInfo!.ConnectionString = ServerConfigMask.Secret),
                 })
        {
            ServerConfigMask.Contains(config).Should().BeTrue();
        }

        // the sentinel is compared ordially: a different shape is a value
        ServerConfigMask.Contains(With(c => c.SshConfig!.Password = "•••••• ")).Should().BeFalse();

        ServerConfigMask.Contains(new ServerConfiguration()).Should().BeFalse();
    }

    [Fact]
    public void Restore_KeepsReplacesAndClearsEachSecretOnItsOwn_AndCarriesTheStoredKey()
    {
        var sent = ServerConfigMask.Mask(Full());

        sent.SshConfig!.PassPhrase = "new-pass-phrase"; // replaced
        sent.WebApiConfig!.Password = null; // cleared (null)
        sent.DataBaseInfo!.ConnectionString = "server=new;pwd=new-secret"; // replaced

        var merged = ServerConfigMask.Restore(sent, Full());

        // the untouched mask keeps the stored value
        merged.SshConfig!.Password.Should().Be("ssh-secret");
        merged.SshConfig.PassPhrase.Should().Be("new-pass-phrase");
        merged.WebApiConfig!.Password.Should().BeNull();
        merged.DataBaseInfo!.ConnectionString.Should().Be("server=new;pwd=new-secret");

        // the key never travels inside the config: the stored one is carried over
        merged.SshConfig.PrivateKey.Should().Be(Key);
        merged.SshConfig.Username.Should().Be("panel");
        merged.SshConfig.HostKeySha256.Should().Be("SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        merged.Transport.Should().Be(ServerTransport.SshTunnel);
        merged.WebApiConfig.InboundId.Should().Be(3);
    }

    [Fact]
    public void Restore_ARemovedKeyClearsTheSecret()
    {
        var sent = ServerConfigMask.Mask(Full());

        sent.SshConfig = null; // the whole block removed
        sent.WebApiConfig = new WebApiConfig { HostName = "127.0.0.1", Port = 2053, Username = "admin" }; // Password removed

        var merged = ServerConfigMask.Restore(sent, Full());

        merged.SshConfig.Should().BeNull();
        merged.WebApiConfig!.Password.Should().BeNull();
        merged.DataBaseInfo!.ConnectionString.Should().Be("server=db;pwd=db-secret", "an untouched mask keeps the stored value");
    }

    [Fact]
    public void Restore_WithoutAStoredConfig_TurnsMasksIntoNull()
    {
        var merged = ServerConfigMask.Restore(ServerConfigMask.Mask(Full()), stored: null);

        merged.SshConfig!.Password.Should().BeNull();
        merged.SshConfig.PassPhrase.Should().BeNull();
        merged.SshConfig.PrivateKey.Should().BeNull();
        merged.WebApiConfig!.Password.Should().BeNull();
        merged.DataBaseInfo!.ConnectionString.Should().BeNull();
    }

    [Fact]
    public void Restore_NeverCarriesASentKey_EvenWithoutAMask()
    {
        var sent = Full();

        sent.SshConfig!.PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----\nsent\n-----END OPENSSH PRIVATE KEY-----";

        var merged = ServerConfigMask.Restore(sent, Full());

        merged.SshConfig!.PrivateKey.Should().Be(Key);
    }

    [Fact]
    public void RejectInlineKey_RefusesAConfigWithAKey()
    {
        var config = Full();

        var error = Assert.Throws<UserException>(() => ServerConfigMask.RejectInlineKey(config));

        error.UserMessage.Should().Be("کلید خصوصی SSH فقط با آپلود فایل ثبت می‌شود؛ داخل کانفیگ پذیرفته نمی‌شود!");
        error.HttpCode.Should().Be(400);
        error.ToString().Should().NotContain(Key, "the key text never reaches a log");

        // any non-null inline key is refused, a blank one too; null, no ssh block and no config pass
        Assert.Throws<UserException>(() => ServerConfigMask.RejectInlineKey(new ServerConfiguration { SshConfig = new SshConfig { PrivateKey = "  " } }));
        ServerConfigMask.RejectInlineKey(new ServerConfiguration { SshConfig = new SshConfig { PrivateKey = null } });
        ServerConfigMask.RejectInlineKey(new ServerConfiguration());
        ServerConfigMask.RejectInlineKey(null);
    }

    [Fact]
    public void NormalizeKey_Trims_BlankIsNull_AndBadShapesAreRefused()
    {
        ServerConfigMask.NormalizeKey(null).Should().BeNull();
        ServerConfigMask.NormalizeKey("  \n").Should().BeNull();

        ServerConfigMask.NormalizeKey("  \n" + Key + "\n  ").Should().Be(Key);

        var bad = Assert.Throws<UserException>(() => ServerConfigMask.NormalizeKey("-----BEGIN RSA PRIVATE KEY-----\nMIIB\n-----END RSA PRIVATE KEY-----"));

        bad.UserMessage.Should().Be("کلید خصوصی SSH معتبر نیست!");

        var oversized = Assert.Throws<UserException>(() => ServerConfigMask.NormalizeKey(
            "-----BEGIN OPENSSH PRIVATE KEY-----\n" + new string('x', SshTunnelConfig.MaxKeyBytes) + "\n-----END OPENSSH PRIVATE KEY-----"));

        oversized.UserMessage.Should().Be("حجم فایل کلید بیش از حد مجاز است!");
    }

    private static ServerConfiguration With(Action<ServerConfiguration> change)
    {
        var config = Full();

        change(config);

        return config;
    }
}
