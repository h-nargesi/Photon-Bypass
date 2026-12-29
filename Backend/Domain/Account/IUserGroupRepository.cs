using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Account;

public interface IUserGroupRepository : IEditableRepository<UserGroupEntity>
{
    Task<UserGroupEntity?> GetById(int id);

    Task<UserGroupEntity?> GetByCode(string code);

    Task<List<UserGroupEntity>> GetAll();

    Task<bool> HasMember(int group_id);

    /// <summary>Puts every non-admin with an empty group into the website group. Returns the row count.</summary>
    Task<int> AssignMissingNonAdmins(int website_group_id);

    /// <summary>
    /// Threshold of the user's group whatever their panel status: a deactivated
    /// debtor keeps the floor of their group (Docs/28 D4). The threshold is
    /// mandatory (Docs/56 D4), so NULL means the user belongs to no group.
    /// </summary>
    Task<int?> GetThresholdOfUser(int user_id);
}
