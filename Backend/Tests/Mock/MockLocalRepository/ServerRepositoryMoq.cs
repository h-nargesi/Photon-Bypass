using System.Text.Json;
using Moq;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Test.MockOptions;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

/// <summary>
/// The server rows of the unit-level hosts. Mirrors the real repository's
/// one rule about the config (Docs/20 D12): a row's <see cref="ServerEntity.Config"/>
/// is attached from the store on every read and never written by
/// <c>Save</c> — the application writes the store itself.
/// </summary>
internal class ServerRepositoryMoq : Mock<IServerRepository>, IUnitLevelService
{
    public readonly Dictionary<int, ServerEntity> Data;

    private readonly ServerConfigStoreMoq store;

    public ServerRepositoryMoq(TransactionalMockDbContext db_context, ServerConfigStoreMoq store) : this(db_context, store, FilePath)
    {
    }

    protected ServerRepositoryMoq(TransactionalMockDbContext db_context, ServerConfigStoreMoq store, string file_path)
    {
        this.store = store;

        var raw_text = File.ReadAllText(file_path)
            .PrepareAllDateTimes();
        Data = JsonSerializer.Deserialize<List<ServerEntity>>(raw_text)?
                   .GroupBy(server => server.Id)
                   .ToDictionary(grouping => grouping.Key, grouping => grouping.First())
               ?? [];

        Setup(repository => repository.GetAllServers())
            .Returns(() => HydrateAsync(Data.Values.OrderBy(server => server.Id)));

        Setup(repository => repository.GetServerById(It.IsAny<int>()))
            .Returns<int>(id =>
            {
                Data.TryGetValue(id, out var server);

                return HydrateAsync(server);
            });

        Setup(repository => repository.FindConflicts(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .Returns<string, string, string, int>((ip, name, domain, exclude_id) =>
            {
                var server_list = Data.Values
                    .Where(server => server.Id != exclude_id &&
                                     (server.IpAddress.Equals(ip, StringComparison.OrdinalIgnoreCase) ||
                                      server.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                                      server.DomainName.Equals(domain, StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                return Task.FromResult(server_list);
            });

        Setup(repository => repository.Save(It.IsAny<ServerEntity>()))
            .Returns<ServerEntity>(server =>
            {
                if (server.Id < 1)
                {
                    server.Id = Data.Values.Select(s => s.Id).DefaultIfEmpty(0).Max() + 1;
                    Data[server.Id] = server;
                    db_context.RegisterUndo(() => Data.Remove(server.Id));
                }
                else if (Data.TryGetValue(server.Id, out var stored))
                {
                    var snapshot = new ServerEntity
                    {
                        Id = stored.Id,
                        IsActive = stored.IsActive,
                        RealmId = stored.RealmId,
                        IpAddress = stored.IpAddress,
                        Name = stored.Name,
                        DomainName = stored.DomainName,
                        CapacityBytes = stored.CapacityBytes,
                        MaxClients = stored.MaxClients,
                        OsType = stored.OsType,
                        Features = stored.Features,
                    };

                    db_context.RegisterUndo(() =>
                    {
                        stored.IsActive = snapshot.IsActive;
                        stored.RealmId = snapshot.RealmId;
                        stored.IpAddress = snapshot.IpAddress;
                        stored.Name = snapshot.Name;
                        stored.DomainName = snapshot.DomainName;
                        stored.CapacityBytes = snapshot.CapacityBytes;
                        stored.MaxClients = snapshot.MaxClients;
                        stored.OsType = snapshot.OsType;
                        stored.Features = snapshot.Features;
                    });

                    stored.IsActive = server.IsActive;
                    stored.RealmId = server.RealmId;
                    stored.IpAddress = server.IpAddress;
                    stored.Name = server.Name;
                    stored.DomainName = server.DomainName;
                    stored.CapacityBytes = server.CapacityBytes;
                    stored.MaxClients = server.MaxClients;
                    stored.OsType = server.OsType;
                    stored.Features = server.Features;
                    // the config is not a column anymore: Save never carries it (the store does)
                }

                return Task.CompletedTask;
            });

        Setup(repository => repository.GetAllActiveRadius())
            .Returns(() => HydrateAsync(Data.Values
                .Where(server => (server.Features & ServerFeature.Radius) != 0)));

        Setup(repository => repository.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(realm_ids =>
            {
                var mask_hash = realm_ids.ToHashSet();

                return HydrateDictionaryAsync(Data.Values
                    .Where(server => mask_hash.Contains(server.RealmId) &&
                                     (server.Features & ServerFeature.Nas) != 0));
            });

        Setup(repository => repository.GetActiveNasInRealmOrAll(It.IsAny<int?>()))
            .Returns<int?>(realm_id => HydrateAsync(Data.Values
                .Where(s => (realm_id == null || s.RealmId == realm_id.Value) && (s.Features & ServerFeature.Nas) != 0)));

        Setup(repository => repository.GetAllActiveNasDomainInRealm(It.IsAny<int?>()))
            .Returns<int?>(realm_id =>
            {
                var domain_name_list = Data.Values
                    .Where(server => (server.RealmId == realm_id || realm_id == null) &&
                                     (server.Features & ServerFeature.Nas) != 0)
                    .Select(nas => nas.DomainName)
                    .ToList();

                return Task.FromResult(domain_name_list);
            });

        Setup(repository => repository.GetActiveNasInfo(It.IsAny<string>()))
            .Returns<string>(ip =>
            {
                var server = Data.Values
                    .FirstOrDefault(server => server.IpAddress == ip &&
                                              (server.Features & ServerFeature.Nas) != 0);

                return HydrateAsync(server);
            });

        Setup(repository => repository.GetServerIdByIpAddress(It.IsAny<IEnumerable<string>>()))
            .Returns<IEnumerable<string>>(ips =>
            {
                var hash_mask = ips.ToHashSet();

                var server_ip_id = Data.Values
                    .Where(server => hash_mask.Contains(server.IpAddress))
                    .ToDictionary(server => server.IpAddress, server => (server.Id, server.RealmId));

                return Task.FromResult(server_ip_id);
            });

        Setup(repository => repository.GetActiveRadiusInRealmOrAll(It.IsAny<int?>()))
            .Returns<int?>(realm_id => HydrateAsync(Data.Values
                .Where(s => (realm_id == null || s.RealmId == realm_id.Value) && (s.Features & ServerFeature.Radius) != 0)));

        Setup(repository => repository.GetLegacyConfigs())
            .Returns(() => Task.FromResult(Data.Values
                .Where(server => server.JsonConfig != null)
                .Select(server => new LegacyServerConfig(server.Id, server.JsonConfig))
                .ToList()));

        Setup(repository => repository.ClearLegacyConfig(It.IsAny<int>()))
            .Returns<int>(id =>
            {
                if (Data.TryGetValue(id, out var server)) server.JsonConfig = null;

                return Task.CompletedTask;
            });

        Setup(repository => repository.DbContext).Returns(db_context);
    }

    /// <summary>Attaches every row's config from the store, as the real repository does (Docs/20 D12).</summary>
    private async Task<List<ServerEntity>> HydrateAsync(IEnumerable<ServerEntity> rows)
    {
        var list = rows.ToList();

        foreach (var row in list)
        {
            row.Config = await store.ReadAsync(row.Id);
        }

        return list;
    }

    private async Task<ServerEntity?> HydrateAsync(ServerEntity? row)
    {
        if (row != null) row.Config = await store.ReadAsync(row.Id);

        return row;
    }

    private async Task<Dictionary<int, List<ServerEntity>>> HydrateDictionaryAsync(IEnumerable<ServerEntity> rows) =>
        (await HydrateAsync(rows))
            .GroupBy(k => k.RealmId)
            .ToDictionary(k => k.Key, k => k.ToList());

    private const string FilePath = "Data/Local/server.json";

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<ServerRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<ServerRepositoryMoq>().Object);
    }
}
