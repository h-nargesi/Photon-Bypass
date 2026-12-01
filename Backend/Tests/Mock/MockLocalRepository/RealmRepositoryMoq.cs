using System.Text.Json;
using Moq;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Test.MockOptions;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class RealmRepositoryMoq : Mock<IRealmRepository>, IUnitLevelService
{
    public Dictionary<int, RealmEntity> Data { get; }

    public RealmRepositoryMoq() : this(FilePath)
    {
    }

    protected RealmRepositoryMoq(string file_path)
    {
        var raw_text = File.ReadAllText(file_path)
            .PrepareAllDateTimes();
        Data = JsonSerializer.Deserialize<List<RealmEntity>>(raw_text)?
            .ToDictionary(k => k.Id) ?? [];

        Setup(repository => repository.FetchAll())
            .Returns(() => Task.FromResult(Data.Values.OrderBy(realm => realm.Id).ToList()));

        Setup(repository => repository.FetchAllActiveRealm())
            .Returns(() =>
            {
                var result = Data.Values.Where(realm => realm.IsActive).ToList();

                return Task.FromResult(result);
            });

        Setup(repository => repository.GetByIds(It.IsAny<List<int>>()))
            .Returns<List<int>>((ids) =>
            {
                var mask = ids.ToHashSet();
                var result = Data.Values.Where(realm => mask.Contains(realm.Id))
                    .ToDictionary(r => r.Id);

                return Task.FromResult(result);
            });

        Setup(repository => repository.Save(It.IsAny<RealmEntity>()))
            .Returns<RealmEntity>(realm =>
            {
                if (realm.Id < 1)
                {
                    realm.Id = Data.Keys.DefaultIfEmpty(0).Max() + 1;
                    Data[realm.Id] = realm;
                }
                else if (Data.TryGetValue(realm.Id, out var stored) && !ReferenceEquals(stored, realm))
                {
                    stored.IsActive = realm.IsActive;
                    stored.Name = realm.Name;
                    stored.Title = realm.Title;
                    stored.CapacityOverrideBytes = realm.CapacityOverrideBytes;
                    stored.LastTrafficSync = realm.LastTrafficSync;
                }

                return Task.CompletedTask;
            });

        Setup(repository => repository.TryLockTrafficSync(It.IsAny<IEnumerable<int>>(), It.IsAny<int>()))
            .Returns<IEnumerable<int>, int>((ids, threshold_seconds) =>
            {
                var mask = ids.ToHashSet();
                var result = Data.Values.Where(realm => mask.Contains(realm.Id))
                    .Select(realm => realm.Id)
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(repository => repository.SetCapacityOverride(It.IsAny<int>(), It.IsAny<long?>()))
            .Returns<int, long?>((id, override_bytes) =>
            {
                if (!Data.TryGetValue(id, out var realm))
                {
                    return Task.FromResult(false);
                }

                realm.CapacityOverrideBytes = override_bytes;

                return Task.FromResult(true);
            });
    }

    private const string FilePath = "Data/Local/realms.json";

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<RealmRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<RealmRepositoryMoq>().Object);
    }

}
