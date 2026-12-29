using System.Text.RegularExpressions;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;

namespace PhotonBypass.Application.Management;

/// <summary>Admin-only group catalog (Docs/28). Managers and users never see it.</summary>
public interface IUserGroupApplication
{
    Task<ApiResult<List<UserGroupRowModel>>> GetList();

    Task<ApiResult> Save(SaveUserGroupModel model);

    Task<ApiResult> Delete(int id);
}

class UserGroupApplication(
    IUserGroupRepository groups,
    Lazy<IPricingPlanRepository> plans,
    Lazy<ISelfServiceGuard> self_service_guard) : IUserGroupApplication
{
    private const int CodeMaxLength = 32;

    private const int TitleMaxLength = 50;

    // the length bound comes from CodeMaxLength: one leading letter, then the rest
    private static readonly Regex CodePattern = new($"^[a-z][a-z0-9-]{{0,{CodeMaxLength - 1}}}$", RegexOptions.Compiled);

    private IUserGroupRepository Groups { get; } = groups;

    private Lazy<IPricingPlanRepository> Plans { get; } = plans;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    public async Task<ApiResult<List<UserGroupRowModel>>> GetList()
    {
        await RequireAdmin();

        var rows = await Groups.GetAll();

        var items = rows.Select(group => new UserGroupRowModel
        {
            Id = group.Id,
            Code = group.Code,
            Title = group.Title,
            Threshold = group.Threshold,
            IsSystem = group.Code == UserGroupEntity.WebsiteCode,
            Created = group.Created,
            CreatedTitle = group.Created.ToPersianString(),
        });

        return ApiResult<List<UserGroupRowModel>>.Success([.. items]);
    }

    public async Task<ApiResult> Save(SaveUserGroupModel model)
    {
        await RequireAdmin();

        var title = model.Title?.Trim() ?? string.Empty;

        if (title.Length < 1 || title.Length > TitleMaxLength)
        {
            throw new UserException("عنوان گروه نامعتبر است!",
                $"User group title length must be 1..{TitleMaxLength}: '{title}'");
        }

        if (model.Threshold is > 0)
        {
            throw new UserException("آستانه باید خالی، صفر یا منفی باشد!",
                $"User group threshold must be null (floor 0) or <= 0: {model.Threshold}");
        }

        if (model.Id is int id)
        {
            var existing = await Groups.GetById(id)
                           ?? throw new UserException("گروه کاربری پیدا نشد!", $"User group not found: id={id}");

            existing.Title = title;
            existing.Threshold = model.Threshold ?? 0;
            await Groups.Save(existing);

            return ApiResult.Success("گروه ذخیره شد.");
        }

        var code = model.Code?.Trim().ToLowerInvariant() ?? string.Empty;

        if (!CodePattern.IsMatch(code))
        {
            throw new UserException("شناسه گروه نامعتبر است!",
                $"User group code must match {CodePattern}: '{code}'");
        }

        if (await Groups.GetByCode(code) != null)
        {
            throw new UserException("این شناسه گروه قبلا استفاده شده است!", $"Duplicate user group code: {code}", 409);
        }

        await Groups.Save(new UserGroupEntity
        {
            Code = code,
            Title = title,
            Threshold = model.Threshold ?? 0,
        });

        return ApiResult.Success("گروه ساخته شد.");
    }

    public async Task<ApiResult> Delete(int id)
    {
        await RequireAdmin();

        var group = await Groups.GetById(id)
                    ?? throw new UserException("گروه کاربری پیدا نشد!", $"User group not found: id={id}");

        if (group.Code == UserGroupEntity.WebsiteCode)
        {
            throw new UserException("گروه وب‌سایت قابل حذف نیست!",
                "The website user group cannot be deleted.");
        }

        if (await Groups.HasMember(id))
        {
            throw new UserException("این گروه عضو دارد و قابل حذف نیست!",
                $"User group still has members: id={id}");
        }

        // the un-cascaded FK_PricingPlan_GroupId would otherwise surface as a
        // raw database error
        if (await Plans.Value.AnyOfGroup(id))
        {
            throw new UserException("این گروه پلن خرید دارد و قابل حذف نیست!",
                $"User group still has pricing plans: id={id}");
        }

        await Groups.Delete(group);

        return ApiResult.Success("گروه حذف شد.");
    }

    private async Task RequireAdmin()
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("این عملیات فقط برای ادمین مجاز است!",
                $"User group admin required: actor={actor.Username}", 403);
        }
    }
}
