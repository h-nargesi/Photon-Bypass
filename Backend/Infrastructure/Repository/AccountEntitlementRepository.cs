using Dapper.FastCrud;
using Dapper.FastCrud.Configuration.StatementOptions.Builders;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class AccountEntitlementRepository(LocalDbContext context)
    : EditableRepository<AccountEntitlementEntity>(context), IAccountEntitlementRepository
{
    public async Task<List<AccountEntitlementEntity>> GetAll()
    {
        return [.. await FindAsync()];
    }

    // Id is the account id (never an identity), so the base Save's "Id > 0
    // means an existing row" would silently update nothing for a missing row:
    // a missing row inserts, an existing one updates
    public override async Task Save(AccountEntitlementEntity entity)
    {
        await DapperDbContext.OpenAsync();

        var updated = await DapperDbContext.Connection.UpdateAsync(entity, AttachTransaction());

        if (!updated)
        {
            await DapperDbContext.Connection.InsertAsync(entity, AttachTransaction());
        }

        await DapperDbContext.EventService.CallOnSave(this, new EntityEventArgs<AccountEntitlementEntity>(entity));
    }

    private Action<IStandardSqlStatementOptionsBuilder<AccountEntitlementEntity>>? AttachTransaction()
    {
        if (DapperDbContext.CurrentTransaction == null) return null;

        return statement => statement.AttachToTransaction(DapperDbContext.CurrentTransaction);
    }
}
