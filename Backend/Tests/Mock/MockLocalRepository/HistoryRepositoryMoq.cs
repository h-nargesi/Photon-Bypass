using Moq;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class HistoryRepositoryMoq : Mock<IHistoryRepository>, IUnitLevelService
{
    public readonly List<HistoryEntity> Data = [];

    public HistoryRepositoryMoq(TransactionalMockDbContext db_context)
    {
        Setup(x => x.GetHistory(It.IsAny<int>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>()))
            .Returns<int, DateTime?, DateTime?>((user_id, from, to) =>
            {
                IEnumerable<HistoryEntity> result = Data.Where(h => h.Target == user_id);

                if (from.HasValue)
                {
                    result = result.Where(h => h.Created >= from.Value);
                }

                if (to.HasValue)
                {
                    result = result.Where(h => h.Created <= to.Value);
                }

                return Task.FromResult(result.ToList());
            });

        Setup(x => x.GetLastByTitle(It.IsAny<string>()))
            .Returns<string>(title => Task.FromResult(Data
                .Where(h => h.Title == title)
                .GroupBy(h => h.Target)
                .Select(g => g.OrderByDescending(h => h.Id).First())
                .ToDictionary(h => h.Target)));

        Setup(x => x.GetLastByTitle(It.IsAny<int>(), It.IsAny<string>()))
            .Returns<int, string>((user_id, title) => Task.FromResult(Data
                .Where(h => h.Target == user_id && h.Title == title)
                .OrderByDescending(h => h.Id)
                .FirstOrDefault()));

        Setup(x => x.Save(It.IsAny<HistoryEntity>()))
            .Returns<HistoryEntity>(entity =>
            {
                entity.Id = Data.Count > 0 ? Data.Max(h => h.Id) + 1 : 1;
                Data.Add(entity);
                db_context.RegisterUndo(() => Data.Remove(entity));

                return Task.CompletedTask;
            });

        Setup(x => x.Save(It.IsAny<string>(), It.IsAny<HistoryEntity>()))
            .Returns<string, HistoryEntity>((_, entity) =>
            {
                entity.Id = Data.Count > 0 ? Data.Max(h => h.Id) + 1 : 1;
                Data.Add(entity);
                db_context.RegisterUndo(() => Data.Remove(entity));

                return Task.CompletedTask;
            });

        Setup(x => x.Save(It.IsAny<IEnumerable<HistoryEntity>>()))
            .Returns<IEnumerable<HistoryEntity>>(entities =>
            {
                foreach (var entity in entities)
                {
                    entity.Id = Data.Count > 0 ? Data.Max(h => h.Id) + 1 : 1;
                    Data.Add(entity);
                    db_context.RegisterUndo(() => Data.Remove(entity));
                }

                return Task.CompletedTask;
            });

        Setup(x => x.DbContext).Returns(db_context);
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<HistoryRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<HistoryRepositoryMoq>().Object);
    }
}
