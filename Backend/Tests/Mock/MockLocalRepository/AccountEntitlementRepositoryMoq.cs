using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class AccountEntitlementRepositoryMoq : Mock<IAccountEntitlementRepository>, IUnitLevelService
{
    public readonly List<AccountEntitlementEntity> Data = [];

    public AccountEntitlementRepositoryMoq()
    {
        Setup(repository => repository.GetAll())
            .Returns(() => Task.FromResult(Data.ToList()));

        // the upsert of the real repository (Docs/50 phase 4): Id is the
        // account id, never an identity — a missing row inserts, an existing
        // one updates
        Setup(repository => repository.Save(It.IsAny<AccountEntitlementEntity>()))
            .Returns<AccountEntitlementEntity>(entity =>
            {
                var existed = Data.FirstOrDefault(row => row.Id == entity.Id);

                if (existed != null)
                {
                    Data.Remove(existed);
                }

                Data.Add(entity);

                return Task.CompletedTask;
            });

        Setup(repository => repository.Save(It.IsAny<IEnumerable<AccountEntitlementEntity>>()))
            .Returns<IEnumerable<AccountEntitlementEntity>>(entities =>
            {
                foreach (var entity in entities)
                {
                    var existed = Data.FirstOrDefault(row => row.Id == entity.Id);

                    if (existed != null)
                    {
                        Data.Remove(existed);
                    }

                    Data.Add(entity);
                }

                return Task.CompletedTask;
            });
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<AccountEntitlementRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<AccountEntitlementRepositoryMoq>().Object);
    }
}
