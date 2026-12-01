using PhotonBypass.Domain.Repository;
using PhotonBypass.Domain.Servers.Entity;

namespace PhotonBypass.Domain.Servers;

public interface IRealmRepository : IEditableRepository<RealmEntity>
{
    /// <summary>Every realm, inactive included — the admin editor (idea 8).</summary>
    Task<List<RealmEntity>> FetchAll();

    Task<List<RealmEntity>> FetchAllActiveRealm();

    Task<Dictionary<int, RealmEntity>> GetByIds(List<int> ids);

    Task<List<int>> TryLockTrafficSync(IEnumerable<int> ids, int threshold_seconds);

    Task<bool> SetCapacityOverride(int realm_id, long? override_bytes);
}