using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class DataPlaneBindingRepository(LocalDbContext context)
    : EditableRepository<DataPlaneBindingEntity>(context), IDataPlaneBindingRepository
{
    public async Task<Dictionary<int, DataPlaneBindingEntity>> GetByAccountIds(IEnumerable<int> account_ids)
    {
        var id_list = account_ids.Distinct().ToList();

        if (id_list.Count == 0) return [];

        var result = await FindAsync(statement => statement
            .Where($"{nameof(DataPlaneBindingEntity.AccountId)} in @account_ids")
            .WithParameters(new { account_ids = id_list }));

        return result.ToDictionary(binding => binding.AccountId);
    }

    public async Task<DataPlaneBindingEntity?> GetByAccount(int account_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(DataPlaneBindingEntity.AccountId)} = @account_id")
            .WithParameters(new { account_id }));

        return result.FirstOrDefault();
    }
}
