using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Application.Account;

/// <summary>
/// Initial group at user creation (Docs/28). Later owner changes do not move
/// the group; only an explicit admin edit does.
/// </summary>
public interface IUserGroupAssignment
{
    Task AssignOnCreate(PanelUserEntity account, PanelUserEntity? actor, int? explicit_group_id);

    Task<UserGroupEntity> RequireGroup(int group_id);
}

class UserGroupAssignment(
    IUserGroupRepository groups,
    IPanelUserRepository panel_users) : IUserGroupAssignment
{
    private IUserGroupRepository Groups { get; } = groups;

    private IPanelUserRepository PanelUsers { get; } = panel_users;

    public async Task AssignOnCreate(PanelUserEntity account, PanelUserEntity? actor, int? explicit_group_id)
    {
        if (account.Type == PanelUserType.Admin)
        {
            account.GroupId = null;
            return;
        }

        if (explicit_group_id != null && actor?.Type != PanelUserType.Admin)
        {
            throw new UserException("تعیین گروه فقط برای ادمین مجاز است!",
                $"Non-admin tried to set a group on create: actor={actor?.Username}, group={explicit_group_id}");
        }

        // An owner fixes the initial group. An explicit group applies only
        // when the new user has no owner.
        if (account.Owner is int owner_id)
        {
            var owner = await PanelUsers.GetActiveUser(owner_id)
                        ?? throw new UserException("مدیر پیدا نشد!", $"Owner not found: id={owner_id}");

            if (owner.GroupId == null)
            {
                throw new UserException("این مدیر گروه کاربری ندارد؛ ابتدا گروه او را تعیین کنید!",
                    $"Owner has no group: owner={owner.Username}");
            }

            account.GroupId = owner.GroupId;
            return;
        }

        if (explicit_group_id != null)
        {
            account.GroupId = (await RequireGroup(explicit_group_id.Value)).Id;
            return;
        }

        if (actor?.Type == PanelUserType.Manager)
        {
            if (actor.GroupId == null)
            {
                throw new UserException("این مدیر گروه کاربری ندارد؛ ابتدا گروه او را تعیین کنید!",
                    $"Manager has no group: actor={actor.Username}");
            }

            account.GroupId = actor.GroupId;
            return;
        }

        account.GroupId = (await Website()).Id;
    }

    public async Task<UserGroupEntity> RequireGroup(int group_id)
    {
        return await Groups.GetById(group_id)
               ?? throw new UserException("گروه کاربری پیدا نشد!", $"User group not found: id={group_id}");
    }

    private async Task<UserGroupEntity> Website()
    {
        return await Groups.GetByCode(UserGroupEntity.WebsiteCode)
               ?? throw new UserException("گروه پیش‌فرض وب‌سایت پیدا نشد!",
                   "The website user group is missing.");
    }
}
