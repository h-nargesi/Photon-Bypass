using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface IAccountEntitlementRepository : IEditableRepository<AccountEntitlementEntity>
{
    /// <summary>Every materialized row (one per VPN account — Docs/50 §3).</summary>
    Task<List<AccountEntitlementEntity>> GetAll();
}
