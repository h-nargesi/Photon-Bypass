using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;
using PhotonBypass.Test;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class UserGroupRepositoryMoq : Mock<IUserGroupRepository>, IUnitLevelService
{
    public List<UserGroupEntity> Data { get; } =
    [
        new()
        {
            Id = 1,
            Code = UserGroupEntity.WebsiteCode,
            Title = "وب سایت",
            // Docs/56 D4: mandatory floor — the mock seeds the default 0
            Threshold = 0,
            Created = new DateTime(2026, 1, 1),
        },
    ];

    public UserGroupRepositoryMoq(PanelUserRepositoryMoq panel_users)
    {
        Setup(x => x.GetById(It.IsAny<int>()))
            .Returns<int>(id => Task.FromResult(Data.FirstOrDefault(group => group.Id == id)));

        Setup(x => x.GetByCode(It.IsAny<string>()))
            .Returns<string>(code => Task.FromResult(Data.FirstOrDefault(group => group.Code == code)));

        Setup(x => x.GetAll())
            .Returns(() => Task.FromResult(Data.OrderBy(group => group.Code).ToList()));

        Setup(x => x.GetThresholdOfUser(It.IsAny<int>()))
            .Returns<int>(user_id =>
            {
                // the effective floor (Docs/51 §4): the personal override when
                // set, otherwise the group threshold; NULL only when the user
                // belongs to no group
                var user = panel_users.Data.Values.FirstOrDefault(user => user.Id == user_id);
                var group_threshold = Data.FirstOrDefault(group => group.Id == user?.GroupId)?.Threshold;

                return Task.FromResult(user?.PersonalThreshold ?? group_threshold);
            });

        Setup(x => x.HasMember(It.IsAny<int>()))
            .Returns<int>(id => Task.FromResult(panel_users.Data.Values.Any(user => user.GroupId == id)));

        Setup(x => x.AssignMissingNonAdmins(It.IsAny<int>()))
            .Returns<int>(website_id =>
            {
                var count = 0;

                foreach (var user in panel_users.Data.Values)
                {
                    if (user.GroupId == null && user.Type != PanelUserType.Admin)
                    {
                        user.GroupId = website_id;
                        count++;
                    }
                }

                return Task.FromResult(count);
            });

        Setup(x => x.Save(It.IsAny<UserGroupEntity>()))
            .Callback<UserGroupEntity>(group =>
            {
                if (group.Id == 0)
                {
                    group.Id = Data.Count == 0 ? 1 : Data.Max(row => row.Id) + 1;
                    Data.Add(group);
                }
            });

        Setup(x => x.Delete(It.IsAny<UserGroupEntity>()))
            .Callback<UserGroupEntity>(group => Data.RemoveAll(row => row.Id == group.Id));

        Setup(x => x.DbContext).Returns(global::Moq.Mock.Of<IDbContext>());
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<UserGroupRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<UserGroupRepositoryMoq>().Object);
    }
}
