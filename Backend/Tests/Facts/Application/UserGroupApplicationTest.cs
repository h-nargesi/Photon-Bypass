using FluentAssertions;
using PhotonBypass.Application.Management;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// The admin group catalog's delete guards (Docs/28): the system group,
/// membership and the pricing plans bound to the group — the un-cascaded
/// FK_PricingPlan_GroupId must never surface as a raw database error.
/// </summary>
public class UserGroupApplicationTest : UnitLevelServiceInitializer
{
    [Fact]
    public async Task Delete_GroupWithPlans_IsRefusedWithThePersianMessage()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        provider.GetRequiredService<UserGroupRepositoryMoq>().Data.Add(new UserGroupEntity
        {
            Id = 20,
            Code = "partners",
            Title = "شرکا",
        });

        provider.GetRequiredService<PricingPlanRepositoryMoq>().Data.Add(new PricingPlanEntity
        {
            Id = 20,
            GroupId = 20,
            Name = "basic",
            Title = "پایه",
            Description = "",
            CalculatorCode = "unused",
        });

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IUserGroupApplication>().Delete(20));

        error.UserMessage.Should().Be("این گروه پلن خرید دارد و قابل حذف نیست!");
        provider.GetRequiredService<UserGroupRepositoryMoq>().Data.Should().Contain(group => group.Id == 20);
    }

    [Fact]
    public async Task Delete_GroupWithMembers_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        provider.GetRequiredService<UserGroupRepositoryMoq>().Data.Add(new UserGroupEntity
        {
            Id = 21,
            Code = "staff",
            Title = "کارمندان",
        });

        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User2"].GroupId = 21;

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IUserGroupApplication>().Delete(21));

        error.UserMessage.Should().Be("این گروه عضو دارد و قابل حذف نیست!");
    }

    [Fact]
    public async Task Delete_WebsiteGroup_IsRefused()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        var website = provider.GetRequiredService<UserGroupRepositoryMoq>().Data.Single(group => group.Code == UserGroupEntity.WebsiteCode);

        var error = await Assert.ThrowsAsync<UserException>(() =>
            provider.GetRequiredService<IUserGroupApplication>().Delete(website.Id));

        error.UserMessage.Should().Be("گروه وب‌سایت قابل حذف نیست!");
    }

    [Fact]
    public async Task Delete_CleanGroup_Succeeds()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        AsAdmin(provider);

        provider.GetRequiredService<UserGroupRepositoryMoq>().Data.Add(new UserGroupEntity
        {
            Id = 22,
            Code = "empty",
            Title = "خالی",
        });

        var result = await provider.GetRequiredService<IUserGroupApplication>().Delete(22);

        result.Code.Should().Be(200);
        provider.GetRequiredService<UserGroupRepositoryMoq>().Data.Should().NotContain(group => group.Id == 22);
    }

    private static void AsAdmin(IServiceProvider provider)
    {
        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User99"].Type = PanelUserType.Admin;
        provider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User99");
    }
}
