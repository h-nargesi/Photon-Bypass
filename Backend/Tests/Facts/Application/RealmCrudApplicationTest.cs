using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Admin realm editor (idea 8): create and update on the existing columns,
/// unique name and customer-facing title, and the three capacity-override states.
/// </summary>
public class RealmCrudApplicationTest : UnitLevelServiceInitializer
{
    private const long OnePebibyte = 1L << 50;

    private static SaveRealmModel Model(
        int id = 0,
        string name = "Realm-New",
        string? title = "سرور تازه",
        bool active = true,
        long? capacity = null)
    {
        return new SaveRealmModel
        {
            Id = id,
            Name = name,
            Title = title,
            IsActive = active,
            CapacityOverrideBytes = capacity,
        };
    }

    [Fact]
    public async Task GetList_AdminOnly_IncludesInactiveRealms()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IRealmCrudApplication>();

        job_context.InjectJobContext(4, "User4", "User4");

        (await Assert.ThrowsAsync<UserException>(() => application.GetList()))
            .HttpCode.Should().Be(403);

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        var list = (await application.GetList()).Data!;

        Assert.Contains(list, realm => realm.Name == "Realm-LO-2" && !realm.IsActive);
        Assert.Contains(list, realm => realm.Name == "Realm-LO-1" && realm.Title == "سرور تست ۱");
    }

    [Fact]
    public async Task Save_CreateAndUpdate_KeepsTrafficSyncAndBlankTitle()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IRealmCrudApplication>();
        var realms = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();

        await application.Save(Model(name: "Realm-Blank", title: "   ", capacity: 0));

        var created = Assert.Single(realms.Data.Values, realm => realm.Name == "Realm-Blank");

        Assert.Null(created.Title);
        Assert.Equal(0, created.CapacityOverrideBytes);
        Assert.Equal(created.Name, created.DisplayTitle);

        var synced = new DateTime(2026, 1, 2, 3, 4, 5);
        created.LastTrafficSync = synced;

        await application.Save(Model(id: created.Id, name: "Realm-Blank", title: "عنوان تازه", capacity: null));

        Assert.Equal("عنوان تازه", realms.Data[created.Id].Title);
        Assert.Null(realms.Data[created.Id].CapacityOverrideBytes);
        Assert.Equal(synced, realms.Data[created.Id].LastTrafficSync);
    }

    [Fact]
    public async Task Save_DuplicateNameAndDisplayTitle_AreConflicts()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IRealmCrudApplication>();

        (await Assert.ThrowsAsync<UserException>(() => application.Save(Model(name: "realm-lo-1", title: "دیگر"))))
            .HttpCode.Should().Be(409);

        (await Assert.ThrowsAsync<UserException>(() => application.Save(Model(name: "Realm-Other", title: "سرور تست ۱"))))
            .UserMessage.Should().Contain("عنوان نمایشی");

        // a title that repeats another realm's name (its fallback display) collides too
        (await Assert.ThrowsAsync<UserException>(() => application.Save(Model(name: "Realm-Other", title: "Realm-LO-A"))))
            .UserMessage.Should().Contain("عنوان نمایشی");
    }

    [Fact]
    public async Task Save_CapacityOverride_RejectsNegativeAndAboveOnePebibyte()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IRealmCrudApplication>();
        var realms = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();

        (await Assert.ThrowsAsync<UserException>(() => application.Save(Model(capacity: -1))))
            .UserMessage.Should().Contain("معتبر نیست");

        (await Assert.ThrowsAsync<UserException>(() => application.Save(Model(capacity: OnePebibyte + 1))))
            .UserMessage.Should().Contain("بیش از حد بزرگ");

        await application.Save(Model(name: "Realm-Cap", title: "سقف", capacity: OnePebibyte));

        Assert.Equal(OnePebibyte, Assert.Single(realms.Data.Values, realm => realm.Name == "Realm-Cap").CapacityOverrideBytes);
    }

    [Fact]
    public async Task Save_UnknownId_Throws()
    {
        using var scope = App.Services.CreateScope();
        await InjectAdminAsync(scope);
        var application = scope.ServiceProvider.GetRequiredService<IRealmCrudApplication>();

        (await Assert.ThrowsAsync<UserException>(() => application.Save(Model(id: 9900, name: "Missing", title: "نیست"))))
            .UserMessage.Should().Contain("پیدا نشد");
    }

    private static async Task InjectAdminAsync(IServiceScope scope)
    {
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User99");

        await Task.CompletedTask;
    }
}
