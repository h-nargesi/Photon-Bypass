using Microsoft.Extensions.DependencyInjection;
using Moq;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class DataPlaneBindingRepositoryMoq : Mock<IDataPlaneBindingRepository>, IUnitLevelService
{
    public readonly List<DataPlaneBindingEntity> Data = [];

    public DataPlaneBindingRepositoryMoq()
    {
        // reads answer clones (the renewal-moq convention): an in-flight
        // mutation of a loaded binding must never leak into the stored rows
        // when the transaction rolls back
        Setup(repository => repository.GetByAccountIds(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(account_ids =>
            {
                var mask = account_ids.ToHashSet();

                return Task.FromResult(Data.Where(binding => mask.Contains(binding.AccountId))
                    .Select(Clone)
                    .ToDictionary(binding => binding.AccountId));
            });

        Setup(repository => repository.GetByAccount(It.IsAny<int>()))
            .Returns<int>(account_id =>
                Task.FromResult(Data.Where(binding => binding.AccountId == account_id)
                    .Select(Clone).FirstOrDefault()));

        Setup(repository => repository.Save(It.IsAny<DataPlaneBindingEntity>()))
            .Returns<DataPlaneBindingEntity>(entity =>
            {
                Save(entity);

                return Task.CompletedTask;
            });

        Setup(repository => repository.Save(It.IsAny<IEnumerable<DataPlaneBindingEntity>>()))
            .Returns<IEnumerable<DataPlaneBindingEntity>>(entities =>
            {
                foreach (var entity in entities)
                {
                    Save(entity);
                }

                return Task.CompletedTask;
            });
    }

    private void Save(DataPlaneBindingEntity entity)
    {
        var existed = Data.FirstOrDefault(binding => binding.Id == entity.Id || binding.AccountId == entity.AccountId);

        if (existed != null)
        {
            Data.Remove(existed);
            entity.Id = existed.Id;
        }
        else
        {
            entity.Id = entity.Id > 0 ? entity.Id : 10000000 + Data.Count;
        }

        Data.Add(entity);
    }

    private static DataPlaneBindingEntity Clone(DataPlaneBindingEntity binding)
    {
        return new DataPlaneBindingEntity
        {
            Id = binding.Id,
            AccountId = binding.AccountId,
            ServerId = binding.ServerId,
            CounterAnchor = binding.CounterAnchor,
            LastPollAt = binding.LastPollAt,
            Created = binding.Created,
            UpdatedAt = binding.UpdatedAt,
        };
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<DataPlaneBindingRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<DataPlaneBindingRepositoryMoq>().Object);
    }
}
