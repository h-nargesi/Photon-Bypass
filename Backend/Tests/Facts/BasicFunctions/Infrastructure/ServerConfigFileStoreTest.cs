using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Infra.Services;
using Moq;

namespace PhotonBypass.Test.Facts.BasicFunctions.Infrastructure;

/// <summary>
/// The file-backed server configuration store (Docs/20 D7–D9, D12): the
/// config and its key as two files, camel-case and indented for hand edits,
/// read back case-insensitively, cached by (write time, length), replaced
/// atomically, and refused inside the served tree.
/// </summary>
public class ServerConfigFileStoreTest : IDisposable
{
    private const string Key = "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----";

    private readonly string root = Path.Combine(Path.GetTempPath(), "photon-bypass-tests", "store-" + Guid.NewGuid().ToString("N"));

    /// <summary>A sibling of <c>httpdocs</c>, the way the vhost layout puts it (Docs/19).</summary>
    private readonly string directory;

    public ServerConfigFileStoreTest()
    {
        directory = Path.Combine(root, "config");
        Directory.CreateDirectory(Path.Combine(root, "httpdocs"));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private ServerConfigFileStore Store(string? path = null, string? content_root = null) => new(
        Options.Create(new ServerConfigOptions { Path = path ?? directory }),
        // the content root is httpdocs (created by the fixture): the files' folder is its sibling
        Moq.Mock.Of<IHostEnvironment>(environment => environment.ContentRootPath == (content_root ?? Path.Combine(root, "httpdocs"))));

    private static ServerConfiguration Tunnel() => new()
    {
        Transport = ServerTransport.SshTunnel,
        SshConfig = new SshConfig { Username = "panel", Password = "ssh-secret", Port = 2222, PassPhrase = "phrase", HostKeySha256 = "SHA256:AAAA", PrivateKey = Key },
        WebApiConfig = new WebApiConfig { HostName = "127.0.0.1", Port = 2053, Username = "admin", Password = "api-secret" },
        DataBaseInfo = new DataBaseInfo { Type = "mysql", ConnectionString = "server=db" },
    };

    [Fact]
    public async Task Write_ThenRead_RoundTrips_TheKeyFromItsOwnFile()
    {
        var store = Store();
        var config = Tunnel();

        store.Exists(7).Should().BeFalse();
        (await store.ReadAsync(7)).Should().BeNull();

        await store.WriteAsync(7, config);

        store.Exists(7).Should().BeTrue();
        store.HasSshKey(7).Should().BeFalse("the config write never writes the key");

        var read = await store.ReadAsync(7);

        read.Should().BeEquivalentTo(config, options => options.Excluding(c => c.SshConfig!.PrivateKey));
        read!.SshConfig!.PrivateKey.Should().BeNull("the key has its own file");

        await store.WriteKeyAsync(7, "  \n" + Key + "\n  ");

        store.HasSshKey(7).Should().BeTrue();
        (await store.ReadKeyAsync(7)).Should().Be(Key, "the key is trimmed like the application trims it");
        (await store.ReadAsync(7))!.SshConfig!.PrivateKey.Should().Be(Key);

        // the key file stands alone: it is there before a config exists
        await store.WriteKeyAsync(8, Key);

        store.HasSshKey(8).Should().BeTrue();
        store.Exists(8).Should().BeFalse();
        (await store.ReadAsync(8)).Should().BeNull("no config: the key alone is not a config");
        (await store.ReadKeyAsync(8)).Should().Be(Key);

        // a blank key removes the file
        await store.WriteKeyAsync(8, "   ");

        store.HasSshKey(8).Should().BeFalse();
        File.Exists(Path.Combine(directory, "8.key")).Should().BeFalse();
        (await store.ReadKeyAsync(8)).Should().BeNull();
    }

    [Fact]
    public async Task TheConfigFile_IsIndentedCamelCase_WithoutAnyKey_AndReplacedAtomically()
    {
        var store = Store();

        await store.WriteAsync(7, Tunnel());
        await store.WriteKeyAsync(7, Key);

        var text = await File.ReadAllTextAsync(Path.Combine(directory, "7.config"));

        text.Should().Contain("\"transport\": \"SshTunnel\"").And.Contain("\"hostKeySha256\": \"SHA256:AAAA\"");
        text.Should().Contain("\n  \"sshConfig\": {", "indented: a hand edit is the point of the files");
        text.Should().NotContain("privateKey").And.NotContain(Key);
        (await File.ReadAllTextAsync(Path.Combine(directory, "7.key"))).Should().Be(Key);

        await store.WriteAsync(7, Tunnel());

        Directory.GetFiles(directory, "*.tmp").Should().BeEmpty("the replace goes through a sibling temp file that never stays behind");
        Directory.GetFiles(directory).Select(Path.GetFileName).Should().BeEquivalentTo("7.config", "7.key");
    }

    [Fact]
    public async Task Read_IsCaseInsensitive_AndReturnsAFreshObjectPerCall()
    {
        var store = Store();

        await File.WriteAllTextAsync(Path.Combine(directory, "7.config"),
            "{ \"TRANSPORT\": \"SshTunnel\", \"SSHCONFIG\": { \"USERNAME\": \"panel\", \"PORT\": 2222 }, \"WEBAPICONFIG\": { \"HOSTNAME\": \"127.0.0.1\", \"PORT\": 2053 } }");

        var first = await store.ReadAsync(7);
        var second = await store.ReadAsync(7);

        first!.Transport.Should().Be(ServerTransport.SshTunnel);
        first.SshConfig!.Username.Should().Be("panel");
        first.SshConfig.Port.Should().Be(2222);
        first.WebApiConfig!.Port.Should().Be(2053);

        first.Should().NotBeSameAs(second, "a caller mutating its copy never poisons the next reader");
        first.SshConfig.Port = 1;
        second!.SshConfig!.Port.Should().Be(2222);
    }

    [Fact]
    public async Task AnInlineKeyInAHandEditedFile_CountsOnlyWhileNoKeyFileExists()
    {
        var store = Store();

        await File.WriteAllTextAsync(Path.Combine(directory, "7.config"),
            JsonSerializer.Serialize(new ServerConfiguration { SshConfig = new SshConfig { Username = "panel", PrivateKey = "inline-key" } }));

        (await store.ReadAsync(7))!.SshConfig!.PrivateKey.Should().Be("inline-key", "no key file: the hand-written one is honored");

        await store.WriteKeyAsync(7, Key);

        (await store.ReadAsync(7))!.SshConfig!.PrivateKey.Should().Be(Key, "the key file wins: the key has exactly one home");
    }

    [Fact]
    public async Task AMalformedFile_ReadsAsNone_ButStillCountsAsStored()
    {
        var store = Store();

        await File.WriteAllTextAsync(Path.Combine(directory, "7.config"), "{ \"sshConfig\": { \"Username\": ");

        store.Exists(7).Should().BeTrue("the admin is told to re-enter it (Docs/20 D6), not that nothing is stored");
        (await store.ReadAsync(7)).Should().BeNull();

        await File.WriteAllTextAsync(Path.Combine(directory, "8.config"), "null");

        store.Exists(8).Should().BeTrue();
        (await store.ReadAsync(8)).Should().BeNull();
    }

    [Fact]
    public async Task TheCache_FollowsTheFile_ByWriteTimeAndLength()
    {
        var store = Store();

        await store.WriteAsync(7, Tunnel());

        (await store.ReadAsync(7))!.SshConfig!.Port.Should().Be(2222);

        // a hand edit while the host runs: a new write time and a new length
        var path = Path.Combine(directory, "7.config");
        var text = await File.ReadAllTextAsync(path);

        await Task.Delay(20);
        await File.WriteAllTextAsync(path, text.Replace("\"port\": 2222", "\"port\": 22", StringComparison.Ordinal));

        (await store.ReadAsync(7))!.SshConfig!.Port.Should().Be(22);

        // the same text written again is read again without harm
        await store.WriteAsync(7, Tunnel());

        (await store.ReadAsync(7))!.SshConfig!.Port.Should().Be(2222);
    }

    [Fact]
    public async Task ADeletedFile_ReadsAsNoneAgain()
    {
        var store = Store();

        await store.WriteAsync(7, Tunnel());
        await store.ReadAsync(7);

        File.Delete(Path.Combine(directory, "7.config"));

        store.Exists(7).Should().BeFalse();
        (await store.ReadAsync(7)).Should().BeNull();
    }

    [Fact]
    public void TheConstructor_CreatesTheFolder()
    {
        var fresh = Path.Combine(root, "fresh", "config");

        Directory.Exists(fresh).Should().BeFalse();

        _ = Store(path: fresh);

        Directory.Exists(fresh).Should().BeTrue();
    }

    [Fact]
    public void ResolveDirectory_HonorsTheConfiguredPath_RelativeToTheContentRoot()
    {
        var directory = ServerConfigFileStore.ResolveDirectory("../config", Path.Combine(root, "httpdocs", "app"));

        directory.Should().Be(Path.GetFullPath(Path.Combine(root, "httpdocs", "app", "..", "config")));
    }

    [Fact]
    public void ResolveDirectory_FallsBackToConfigBesideThePrivateFolder()
    {
        // the Plesk layout of Docs/19: httpdocs and private are siblings, config joins them
        Directory.CreateDirectory(Path.Combine(root, "private"));

        var nested = ServerConfigFileStore.ResolveDirectory(null, Path.Combine(root, "httpdocs", "app"));

        nested.Should().Be(Path.GetFullPath(Path.Combine(root, "config")));
        ServerConfigFileStore.ResolveDirectory(null, Path.Combine(root, "httpdocs")).Should().Be(nested);
    }

    [Fact]
    public void ResolveDirectory_WithoutAPrivateFolder_AndWithoutAPath_NamesTheSetting()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ServerConfigFileStore.ResolveDirectory(null, Path.Combine(root, "httpdocs")));

        error.Message.Should().Contain("ServerConfigOptions:Path");
    }

    [Theory]
    [InlineData("config")]
    [InlineData("wwwroot/config")]
    [InlineData("wwwroot")]
    [InlineData(".")]
    [InlineData("../httpdocs")]
    public void ResolveDirectory_RefusesAFolderInsideTheServedTree(string path)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ServerConfigFileStore.ResolveDirectory(path, Path.Combine(root, "httpdocs")));

        error.Message.Should().Contain("inside the served tree").And.Contain("ServerConfigOptions:Path");
    }

    [Fact]
    public void TheConstructor_RefusesAFolderInsideTheServedTree_Too()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Store(path: "wwwroot/config", content_root: Path.Combine(root, "httpdocs")));

        error.Message.Should().Contain("inside the served tree");
    }

    [Fact]
    public async Task KeyFiles_AreReadableByTheServiceAccountOnly_OnUnix()
    {
        if (System.OperatingSystem.IsWindows()) return;

        var store = Store();

        await store.WriteKeyAsync(7, Key);

        File.GetUnixFileMode(Path.Combine(directory, "7.key"))
            .Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite, "a private key on disk is the service account's business");
    }
}
