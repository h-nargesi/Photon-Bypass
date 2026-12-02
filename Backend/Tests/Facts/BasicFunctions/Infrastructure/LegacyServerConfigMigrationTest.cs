using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Infra.Services;
using Moq;

namespace PhotonBypass.Test.Facts.BasicFunctions.Infrastructure;

/// <summary>
/// The one-time startup sweep of the legacy <c>Server.Config</c> column
/// (Docs/20 D10): a readable row becomes files and loses its column value,
/// an unreadable one is kept, a file already present only gets the column
/// cleared, a failing database never stops the host, and a second run does nothing.
/// </summary>
public class LegacyServerConfigMigrationTest : IDisposable
{
    private const string Key = "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----";

    private readonly string root = Path.Combine(Path.GetTempPath(), "photon-bypass-tests", "migration-" + Guid.NewGuid().ToString("N"));

    private readonly string directory;

    private readonly Mock<IServerRepository> repo = new();

    private readonly List<LegacyServerConfig> legacy = [];

    private readonly List<int> cleared = [];

    private readonly ServerConfigFileStore store;

    private readonly Func<string, string>? unprotect_backup;

    public LegacyServerConfigMigrationTest()
    {
        unprotect_backup = ServerConfigProtection.UnprotectImpl;

        // the content root is httpdocs, the files' folder its sibling
        Directory.CreateDirectory(Path.Combine(root, "httpdocs"));
        directory = Path.Combine(root, "config");

        store = new ServerConfigFileStore(Options.Create(new ServerConfigOptions { Path = directory }),
            Moq.Mock.Of<IHostEnvironment>(environment => environment.ContentRootPath == Path.Combine(root, "httpdocs")));

        repo.Setup(r => r.GetLegacyConfigs()).ReturnsAsync(() => [.. legacy]);
        repo.Setup(r => r.ClearLegacyConfig(It.IsAny<int>()))
            .Returns<int>(id =>
            {
                legacy.RemoveAll(row => row.Id == id);
                cleared.Add(id);
                return Task.CompletedTask;
            });
    }

    public void Dispose()
    {
        // the stand-in delegate of the protected-row test goes back to the host's wiring
        ServerConfigProtection.UnprotectImpl = unprotect_backup;

        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private LegacyServerConfigMigration Sweep() => new(ScopeFactoryOf(repo.Object), store);

    private static IServiceScopeFactory ScopeFactoryOf(IServerRepository repository) =>
        new ServiceCollection().AddScoped(_ => repository).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    private static string Json(ServerConfiguration config) => JsonSerializer.Serialize(config);

    [Fact]
    public async Task APlaintextRow_BecomesFiles_AndLosesItsColumnValue()
    {
        var config = new ServerConfiguration
        {
            Transport = ServerTransport.SshTunnel,
            SshConfig = new SshConfig { Username = "panel", Password = "ssh-secret", Port = 2222, HostKeySha256 = "SHA256:AAAA", PrivateKey = Key },
            WebApiConfig = new WebApiConfig { HostName = "127.0.0.1", Port = 2053, Username = "admin", Password = "api-secret" },
        };

        legacy.Add(new LegacyServerConfig(7, Json(config)));

        await Sweep().StartAsync(CancellationToken.None);

        cleared.Should().Equal(7);
        legacy.Should().BeEmpty();
        store.Exists(7).Should().BeTrue();

        var migrated = await store.ReadAsync(7);

        migrated.Should().BeEquivalentTo(config, options => options.Excluding(c => c.SshConfig!.PrivateKey).Excluding(c => c.WebApiConfig!.HttpsUrl));
        migrated!.SshConfig!.PrivateKey.Should().Be(Key, "the inline key of the previous release goes to its own file");
        (await store.ReadKeyAsync(7)).Should().Be(Key);

        var text = await File.ReadAllTextAsync(Path.Combine(directory, "7.config"));

        text.Should().NotContain(Key).And.NotContain("privateKey");
    }

    [Fact]
    public async Task AProtectedRow_FromThePreviousRelease_IsDecrypted_WithItsInlineKey()
    {
        var payload = JsonSerializer.Serialize(new ServerConfiguration
        {
            SshConfig = new SshConfig { Username = "panel", Port = 22, PrivateKey = Key },
            WebApiConfig = new WebApiConfig { Port = 2053 },
        });

        legacy.Add(new LegacyServerConfig(8, "protected:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(payload))));

        // the base64 delegate stands in for Data Protection; a parallel test class
        // swaps the static delegates, so the sweep is repeated until it observed it
        for (var attempt = 0; attempt < 100 && legacy.Count > 0; attempt++)
        {
            ServerConfigProtection.UnprotectImpl = FromBase64;

            await Sweep().StartAsync(CancellationToken.None);

            if (legacy.Count > 0) await Task.Delay(50);
        }

        legacy.Should().BeEmpty("the protected row was decrypted");
        (await store.ReadAsync(8))!.SshConfig!.Username.Should().Be("panel");
        (await store.ReadKeyAsync(8)).Should().Be(Key);
    }

    [Fact]
    public async Task AnUndecryptableRow_IsKept_ForAManualMigration()
    {
        // garbage after the marker: unreadable whatever delegate is in place
        legacy.Add(new LegacyServerConfig(9, "protected:not-base64-payload"));
        legacy.Add(new LegacyServerConfig(10, "protected:"));
        legacy.Add(new LegacyServerConfig(11, "{ not json"));

        await Sweep().StartAsync(CancellationToken.None);

        cleared.Should().BeEmpty();
        legacy.Select(row => row.Id).Should().BeEquivalentTo([9, 10, 11]);
        store.Exists(9).Should().BeFalse();
        store.Exists(10).Should().BeFalse();
        store.Exists(11).Should().BeFalse();
    }

    [Fact]
    public async Task AFileAlreadyThere_OnlyGetsTheColumnCleared_AndItsRescuedKey()
    {
        // a former run stopped after writing the config: the key still lives only in the column
        var config = new ServerConfiguration { SshConfig = new SshConfig { Username = "panel", Port = 22 } };

        await store.WriteAsync(12, config);
        legacy.Add(new LegacyServerConfig(12, Json(new ServerConfiguration { SshConfig = new SshConfig { Username = "panel", Port = 22, PrivateKey = Key } })));

        // and a row whose file and key are both there already
        await store.WriteAsync(13, config);
        await store.WriteKeyAsync(13, Key);
        legacy.Add(new LegacyServerConfig(13, Json(config)));

        await Sweep().StartAsync(CancellationToken.None);

        cleared.Should().Equal(12, 13);
        (await store.ReadAsync(12))!.SshConfig!.Port.Should().Be(22, "the file on disk is not overwritten");
        (await store.ReadKeyAsync(12)).Should().Be(Key, "the key is rescued before the column goes");
        (await store.ReadKeyAsync(13)).Should().Be(Key);
    }

    [Fact]
    public async Task ASecondRun_IsANoOp()
    {
        legacy.Add(new LegacyServerConfig(14, Json(new ServerConfiguration { SshConfig = new SshConfig { Username = "root" } })));

        await Sweep().StartAsync(CancellationToken.None);
        await Sweep().StartAsync(CancellationToken.None);

        cleared.Should().Equal([14], "cleared exactly once");
    }

    [Fact]
    public async Task AFailingDatabase_NeverStopsTheHost()
    {
        repo.Setup(r => r.GetLegacyConfigs()).ThrowsAsync(new InvalidOperationException("database unreachable"));

        var sweep = Sweep();

        await sweep.StartAsync(CancellationToken.None); // no exception
        await sweep.StopAsync(CancellationToken.None);

        cleared.Should().BeEmpty();
    }

    [Fact]
    public async Task AFailureWhileMigrating_IsContained_Too()
    {
        var locked = Path.Combine(directory, "15.config");

        legacy.Add(new LegacyServerConfig(15, Json(new ServerConfiguration())));

        // a directory in place of the file: the atomic replace cannot land
        Directory.CreateDirectory(locked);

        await Sweep().StartAsync(CancellationToken.None);

        legacy.Should().ContainSingle("the row stays for the next start");
    }

    private static string FromBase64(string encoded) =>
        Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
}
