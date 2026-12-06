using PhotonBypass.Application.Account;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Result;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Application.Management;

/// <summary>
/// Admin realm create/update (idea 8). Columns already exist, so this writes
/// <see cref="RealmEntity"/> in place and never touches <c>LastTrafficSync</c>.
/// </summary>
public interface IRealmCrudApplication
{
    Task<ApiResult<List<RealmRowModel>>> GetList();

    Task<ApiResult> Save(SaveRealmModel model);
}

class RealmCrudApplication(
    IRealmRepository realm_repo,
    Lazy<ISelfServiceGuard> self_service_guard) : IRealmCrudApplication
{
    private const int NameMaxLength = 15;

    private const int TitleMaxLength = 50;

    /// <summary>Same unit-mistake ceiling as one server (1 PiB). Automatic capacity (null) is not capped.</summary>
    private const long MaxRealmOverrideBytes = 1L << 50;

    private IRealmRepository RealmRepo { get; } = realm_repo;

    private Lazy<ISelfServiceGuard> SelfServiceGuard { get; } = self_service_guard;

    public async Task<ApiResult<List<RealmRowModel>>> GetList()
    {
        await RequireAdmin();

        var realms = await RealmRepo.FetchAll();

        var items = realms.Select(realm => new RealmRowModel
        {
            Id = realm.Id,
            Name = realm.Name,
            Title = string.IsNullOrWhiteSpace(realm.Title) ? null : realm.Title.Trim(),
            IsActive = realm.IsActive,
            CapacityOverrideBytes = realm.CapacityOverrideBytes,
            Created = realm.Created,
            CreatedTitle = realm.Created.ToPersianString(),
        });

        return ApiResult<List<RealmRowModel>>.Success([.. items]);
    }

    public async Task<ApiResult> Save(SaveRealmModel model)
    {
        await RequireAdmin();

        var name = model.Name?.Trim() ?? string.Empty;
        var title = string.IsNullOrWhiteSpace(model.Title) ? null : model.Title.Trim();

        if (name.Length < 1 || name.Length > NameMaxLength)
        {
            throw new UserException("نام قلمرو نامعتبر است!",
                $"Realm name length must be 1..{NameMaxLength}: '{name}'");
        }

        if (title?.Length > TitleMaxLength)
        {
            throw new UserException("عنوان قلمرو بیش از حد طولانی است!",
                $"Realm title length must be at most {TitleMaxLength}: {title.Length}");
        }

        if (model.CapacityOverrideBytes is < 0)
        {
            throw new UserException("مقدار ظرفیت واردشده معتبر نیست!",
                $"Realm capacity override must be null or non-negative: {model.CapacityOverrideBytes}");
        }

        if (model.CapacityOverrideBytes > MaxRealmOverrideBytes)
        {
            throw new UserException("ظرفیت قلمرو بیش از حد بزرگ است!",
                $"Realm capacity override must not exceed {MaxRealmOverrideBytes} bytes (1 PiB): {model.CapacityOverrideBytes}");
        }

        var realms = await RealmRepo.FetchAll();
        var display = title ?? name;

        if (realms.Any(realm => realm.Id != model.Id &&
                                string.Equals(realm.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UserException("نام قلمرو قبلا استفاده شده است!",
                $"Duplicate realm name: {name}", 409);
        }

        if (realms.Any(realm => realm.Id != model.Id &&
                                string.Equals(realm.DisplayTitle, display, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UserException("عنوان نمایشی قلمرو قبلا استفاده شده است!",
                $"Duplicate realm display title: {display}", 409);
        }

        if (model.Id < 1)
        {
            var created = new RealmEntity
            {
                IsActive = model.IsActive,
                Name = name,
                Title = title,
                CapacityOverrideBytes = model.CapacityOverrideBytes,
            };

            await RealmRepo.Save(created);

            Log.Information("Realm created by admin: id={0}, name={1}, active={2}",
                created.Id, created.Name, created.IsActive);

            return ApiResult.Success("قلمرو ساخته شد.");
        }

        var existing = (await RealmRepo.GetByIds([model.Id])).GetValueOrDefault(model.Id)
                       ?? throw new UserException("قلمرو پیدا نشد!", $"Realm not found. id:{model.Id}");

        existing.Name = name;
        existing.Title = title;
        existing.IsActive = model.IsActive;
        existing.CapacityOverrideBytes = model.CapacityOverrideBytes;

        await RealmRepo.Save(existing);

        Log.Information("Realm updated by admin: id={0}, name={1}, active={2}, override={3}",
            existing.Id, existing.Name, existing.IsActive, existing.CapacityOverrideBytes);

        return ApiResult.Success("قلمرو به‌روزرسانی شد.");
    }

    private async Task RequireAdmin()
    {
        var actor = await SelfServiceGuard.Value.ResolveActor();

        if (actor.Type != PanelUserType.Admin)
        {
            throw new UserException("مدیریت قلمرو فقط برای ادمین مجاز است!",
                $"Realm CRUD is admin-only: actor={actor.Username}, type={actor.Type}", 403);
        }
    }
}
