using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class UserGroupRepository(LocalDbContext context) : EditableRepository<UserGroupEntity>(context), IUserGroupRepository
{
    public async Task<UserGroupEntity?> GetById(int id)
    {
        var rows = await FindAsync(statement => statement
            .Where($"{nameof(UserGroupEntity.Id)} = @id")
            .WithParameters(new { id }));

        return rows.FirstOrDefault();
    }

    public async Task<UserGroupEntity?> GetByCode(string code)
    {
        var rows = await FindAsync(statement => statement
            .Where($"{nameof(UserGroupEntity.Code)} = @code")
            .WithParameters(new { code }));

        return rows.FirstOrDefault();
    }

    public async Task<List<UserGroupEntity>> GetAll()
    {
        var rows = await FindAsync(statement => statement
            .OrderBy($"{nameof(UserGroupEntity.Code)}"));

        return [.. rows];
    }

    public async Task<bool> HasMember(int group_id)
    {
        var sql = $"""
                   select case when exists (
                       select 1 from {PanelUserRepository.TableName}
                       where {nameof(PanelUserEntity.GroupId)} = @group_id
                   ) then 1 else 0 end
                   """;

        return await ExecuteScalarAsync<int>(sql, new { group_id }) == 1;
    }

    public Task<int> AssignMissingNonAdmins(int website_group_id)
    {
        var sql = $"""
                   update {PanelUserRepository.TableName}
                   set {nameof(PanelUserEntity.GroupId)} = @website_group_id
                   where {nameof(PanelUserEntity.GroupId)} is null
                     and {nameof(PanelUserEntity.Type)} <> @admin
                   """;

        return ExecuteAsync(sql, new { website_group_id, admin = (byte)PanelUserType.Admin });
    }

    public async Task<int?> GetThresholdOfUser(int user_id)
    {
        // no status filter: a deactivated debtor keeps the floor of their group.
        // The effective floor (Docs/51 §4, Docs/56 D5): the personal override
        // when set, otherwise the group threshold (NOT NULL since Docs/56 D4).
        // A NULL answer means the user belongs to no group at all (the
        // groupless admin), never a NULL threshold.
        var sql = $"""
                    select isnull(u.{nameof(PanelUserEntity.PersonalThreshold)}, g.{nameof(UserGroupEntity.Threshold)})
                    from {PanelUserRepository.TableName} u
                    inner join {TableName} g on g.{nameof(UserGroupEntity.Id)} = u.{nameof(PanelUserEntity.GroupId)}
                    where u.{nameof(PanelUserEntity.Id)} = @user_id
                    """;

        return await ExecuteScalarAsync<int?>(sql, new { user_id });
    }
}
