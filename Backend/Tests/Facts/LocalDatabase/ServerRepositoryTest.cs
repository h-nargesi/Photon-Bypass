using FluentAssertions;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using Dapper;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// The real server repository against the real database and the real file
/// store (Docs/20 D10, D12): every entity-returning read attaches the row's
/// config from the store, <c>Save</c> never writes it, and the legacy column
/// is only read raw and cleared by the migration pair.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class ServerRepositoryTest : OutSourceLevelServiceInitializer
{
    private const string Package = "DbServerRepo";

    private const string Key = "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----";

    private static int counter;

    [Fact]
    public async Task EveryRead_AttachesTheConfigFromTheStore_AndSaveNeverWritesIt()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(Package, this);

        var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
        var store = scope.ServiceProvider.GetRequiredService<IServerConfigStore>();
        var realm = new RealmEntity { Name = "SRR" + Interlocked.Increment(ref counter), IsActive = true };

        await scope.ServiceProvider.GetRequiredService<IRealmRepository>().Save(realm);

        // 1. a row saved with a config object on it: the config is not a column, the store stays empty
        var nas = NewRow(realm.Id, "10.150.0.1", ServerFeature.Nas | ServerFeature.Ovpn, "ghost");
        var radius = NewRow(realm.Id, "10.150.0.2", ServerFeature.UserManager | ServerFeature.V2ray, "ghost");

        await repo.Save(nas);
        await repo.Save(radius);

        store.Exists(nas.Id).Should().BeFalse("Save never carries the config (Docs/20 D12)");
        (await repo.GetServerById(nas.Id))!.Config.Should().BeNull();
        (await repo.GetServerById(nas.Id))!.JsonConfig.Should().BeNull();

        // 2. the store takes the config and the key: every read attaches both
        var config = new ServerConfiguration
        {
            Transport = ServerTransport.SshTunnel,
            SshConfig = new SshConfig { Username = "panel", Port = 2222, HostKeySha256 = "SHA256:AAAA" },
            WebApiConfig = new WebApiConfig { HostName = "127.0.0.1", Port = 2053, Username = "admin", Password = "api-secret" },
        };

        await store.WriteAsync(nas.Id, config);
        await store.WriteKeyAsync(nas.Id, Key);

        var expected = new ServerConfiguration
        {
            Transport = ServerTransport.SshTunnel,
            SshConfig = new SshConfig { Username = "panel", Port = 2222, HostKeySha256 = "SHA256:AAAA", PrivateKey = Key },
            WebApiConfig = config.WebApiConfig,
        };

        var reads = new List<ServerEntity?>
        {
            (await repo.GetServerById(nas.Id)),
            (await repo.GetAllServers()).Single(s => s.Id == nas.Id),
            (await repo.FindConflicts("10.150.0.1", "none", "none", 0)).Single(),
            (await repo.GetActiveNasInfo("10.150.0.1")),
            (await repo.GetActiveNasInRealmOrAll(null)).Single(s => s.Id == nas.Id),
            (await repo.GetActiveNasInRealmOrAll(realm.Id)).Single(s => s.Id == nas.Id),
            (await repo.GetAllActiveNasInRealm([realm.Id]))[realm.Id].Single(s => s.Id == nas.Id),
        };

        foreach (var read in reads)
        {
            read!.Config.Should().BeEquivalentTo(expected, options => options.Excluding(c => c.WebApiConfig!.HttpsUrl));
        }

        // the radius paths hydrate before their 30 s cache
        var active_radius = await repo.GetAllActiveRadius();
        var radius_in_realm = await repo.GetActiveRadiusInRealmOrAll(realm.Id);

        active_radius.Should().ContainSingle(s => s.Id == radius.Id).Which.Config.Should().BeNull("no config was stored for the radius row");
        radius_in_realm.Should().ContainSingle(s => s.Id == radius.Id).Which.Config.Should().BeNull();

        // the row without a config keeps reading null everywhere
        (await repo.GetServerById(radius.Id))!.Config.Should().BeNull();

        // 3. a changed file reaches the uncached reads at once
        config.SshConfig!.Port = 22;

        await store.WriteAsync(nas.Id, config);

        (await repo.GetServerById(nas.Id))!.Config!.SshConfig!.Port.Should().Be(22);
        (await repo.GetActiveNasInfo("10.150.0.1"))!.Config!.SshConfig!.PrivateKey.Should().Be(Key);
    }

    [Fact]
    public async Task TheLegacyColumn_IsReadRaw_AndCleared()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(Package, this);

        var repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
        var realm = new RealmEntity { Name = "SRL" + Interlocked.Increment(ref counter), IsActive = true };

        await scope.ServiceProvider.GetRequiredService<IRealmRepository>().Save(realm);

        var row = NewRow(realm.Id, "10.151.0.1", ServerFeature.Nas, null);

        await repo.Save(row);

        // what the previous release left: a value in the column, nothing in the store
        const string blob = "protected:legacy-blob";

        // the scope's own connection (left open for the repository calls below)
        var connection = scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;

        await connection.ExecuteAsync("update Server set Config = @blob where Id = @id", new { blob, id = row.Id });

        // a read attaches no config from it: the column is nobody's config anymore
        (await repo.GetServerById(row.Id))!.Config.Should().BeNull();

        var legacy = await repo.GetLegacyConfigs();

        legacy.Should().ContainSingle(l => l.Id == row.Id).Which.Config.Should().Be(blob, "raw: decryption is the migration's");

        await repo.ClearLegacyConfig(row.Id);

        (await repo.GetLegacyConfigs()).Should().NotContain(l => l.Id == row.Id);
        (await repo.GetServerById(row.Id))!.JsonConfig.Should().BeNull();
        (await repo.GetServerById(row.Id))!.Name.Should().Be(row.Name, "the row itself is untouched");
    }

    private static ServerEntity NewRow(int realm_id, string ip, ServerFeature features, string? ghost_username) => new()
    {
        IsActive = true,
        RealmId = realm_id,
        IpAddress = ip,
        Name = "SR" + ip.Replace('.', '-'),
        DomainName = "sr" + ip.Replace('.', '-'),
        CapacityBytes = 1,
        OsType = OperatingSystem.Mikrotik,
        Features = features,
        // an attached object on a new row is ignored by Save: the store is the only writer
        Config = ghost_username == null ? null : new ServerConfiguration { SshConfig = new SshConfig { Username = ghost_username } },
    };
}
