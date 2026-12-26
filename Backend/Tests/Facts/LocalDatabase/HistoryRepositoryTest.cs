using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class HistoryRepositoryTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage1 = "DbTest1";

    [Fact]
    public async Task Insert_FetchSimple()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();
        var user_id = await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>()
            .GetActiveUserId("User99");
        Assert.NotNull(user_id);

        var now = WholeSecond;

        var history = new HistoryEntity()
        {
            Category = EventCategory.Renewal,
            Description = "Description",
            Title = "Title",
            Type = EventType.Success,
            Value = "Value",
            Price = 1200,
            Target = user_id!.Value,
            Created = now.AddDays(-10),
        };

        await history_repo.Save(history);
        var histories = await history_repo.GetHistory(user_id!.Value, now.AddDays(-11), null);

        Assert.NotNull(histories);
        AssertHistories([history], histories.ToDictionary(h => h.Title));
    }

    [Fact]
    public async Task BatchInsert_FetchSimple()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();
        var user_id = await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>()
            .GetActiveUserId("User99");
        Assert.NotNull(user_id);

        var now = WholeSecond;

        var saving_history = new HistoryEntity[]
        {
            new() {
                Category = EventCategory.Renewal,
                Description = "Description",
                Title = "Title1",
                Type = EventType.Success,
                Value = "Value",
                Price = 1200,
                Target = user_id!.Value,
                Created = now.AddDays(-10),
            },
            new() {
                Category = EventCategory.Security,
                Description = "Description2",
                Title = "Title2",
                Type = EventType.Success,
                Value = "Value2",
                Price = 1100,
                Target = user_id!.Value,
                Created = now.AddDays(-9),
            }
        };

        await history_repo.Save(saving_history);
        var histories = await history_repo.GetHistory(user_id!.Value, now.AddDays(-11), null);

        Assert.NotNull(histories);
        AssertHistories(saving_history, histories.ToDictionary(h => h.Title));

        saving_history = [.. histories];
        foreach (var history in histories)
            history.Issuer  = 1;

        await history_repo.Save(saving_history);
        histories = await history_repo.GetHistory(user_id!.Value, now.AddDays(-11), null);

        Assert.NotNull(histories);
        AssertHistories(saving_history, histories.ToDictionary(h => h.Title));
    }

    [Fact]
    public async Task GetHistory_ReturnsNewestFirst()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();
        var user_id = await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>()
            .GetActiveUserId("User99");
        Assert.NotNull(user_id);

        var now = WholeSecond;

        // saved oldest-first; the read must answer newest-first (Docs/48 D5)
        var rows = new[]
        {
            NewHistory(user_id!.Value, "OldRow", now.AddDays(-9)),
            NewHistory(user_id.Value, "MidRow", now.AddDays(-8)),
            NewHistory(user_id.Value, "NewRow", now.AddDays(-7)),
        };
        await history_repo.Save(rows);

        try
        {
            var loaded = await history_repo.GetHistory(user_id.Value, now.AddDays(-10), null);
            // only this test's titles: the class catalog is shared (Docs/18 §3)
            Assert.Equal(["NewRow", "MidRow", "OldRow"],
                loaded.Where(h => h.Title.EndsWith("Row")).Select(h => h.Title).ToArray());
        }
        finally
        {
            await history_repo.Delete(rows);
        }
    }

    [Fact]
    public async Task GetHistory_DateBounds_KeepTheTargetFilter()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();

        var user_id = await user_repo.GetActiveUserId("User99");
        var other_id = await user_repo.GetActiveUserId("User2");
        Assert.NotNull(user_id);
        Assert.NotNull(other_id);

        var now = WholeSecond;

        HistoryEntity[] rows =
        [
            NewHistory(user_id!.Value, "Mine", now.AddDays(-10)),
            NewHistory(other_id!.Value, "Theirs", now.AddDays(-9)),
        ];

        await history_repo.Save(rows);

        async Task<string[]> Titles(DateTime? from, DateTime? to) =>
            (await history_repo.GetHistory(user_id.Value, from, to))
            .Select(history => history.Title)
            .ToArray();

        async Task AssertScopedWindow(DateTime? from, DateTime? to)
        {
            var titles = await Titles(from, to);
            Assert.Contains("Mine", titles);
            Assert.DoesNotContain("Theirs", titles);
        }

        await AssertScopedWindow(null, null);
        await AssertScopedWindow(now.AddDays(-11), null);
        await AssertScopedWindow(null, now.AddDays(-5));
        await AssertScopedWindow(now.AddDays(-11), now.AddDays(-5));

        Assert.Empty(await Titles(now.AddDays(1), null));
    }

    [Fact]
    public async Task GetLastByTitle_ForOneUser_ReturnsTheirLatestRow()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();

        var user_id = await user_repo.GetActiveUserId("User99");
        var other_id = await user_repo.GetActiveUserId("User2");
        Assert.NotNull(user_id);
        Assert.NotNull(other_id);

        var title = "LastByTitle";
        var now = WholeSecond;

        HistoryEntity[] rows =
        [
            NewHistory(user_id!.Value, title, now.AddMinutes(-3), "first"),
            NewHistory(other_id!.Value, title, now.AddMinutes(-2), "theirs"),
            NewHistory(user_id!.Value, title, now.AddMinutes(-1), "second"),
        ];

        try
        {
            await history_repo.Save(rows);

            Assert.All(rows, row => Assert.True(row.Id > 0));

            var last = await history_repo.GetLastByTitle(user_id.Value, title);

            Assert.NotNull(last);
            Assert.Equal(user_id.Value, last!.Target);
            Assert.Equal("second", last.Value);

            Assert.Equal("theirs", (await history_repo.GetLastByTitle(other_id.Value, title))!.Value);

            var all = await history_repo.GetLastByTitle(title);

            Assert.Equal(2, all.Count);
            Assert.Equal("second", all[user_id.Value].Value);
            Assert.Equal("theirs", all[other_id.Value].Value);

            Assert.Null(await history_repo.GetLastByTitle(user_id.Value, "NoSuchTitle"));
            Assert.Null(await history_repo.GetLastByTitle(int.MaxValue, title));
        }
        finally
        {
            await history_repo.Delete(rows);
        }
    }

    [Fact]
    public async Task GetAllHistory_PagesNewestFirstAndSearchesTextAndUsername()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage1, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var history_repo = scope.ServiceProvider.GetRequiredService<IHistoryRepository>();

        var user_id = await user_repo.GetActiveUserId("User99");
        var other_id = await user_repo.GetActiveUserId("User2");
        Assert.NotNull(user_id);
        Assert.NotNull(other_id);

        var now = WholeSecond;

        // unique tokens keep the shared-catalog assertions exact: 25 ordinary
        // rows split over both users + one unique description + one unique value
        var rows = Enumerable.Range(1, 25).Select(i => NewHistory(
                i % 2 == 0 ? other_id!.Value : user_id!.Value,
                $"AllH{i:D2}", now.AddDays(-1)))
            .ToList();
        rows.Add(NewHistory(user_id!.Value, "AllHDesc", now.AddDays(-1), description: "uniq-desc-token"));
        rows.Add(NewHistory(user_id!.Value, "AllHValue", now.AddDays(-1), "uniq-value-token"));

        await history_repo.Save(rows);

        try
        {
            // server paging, newest first (Docs/48 D5): Id desc, 20 of 27
            var (page1, total) = await history_repo.GetAllHistory(null, null, "AllH", 1, 20);
            Assert.Equal(rows.Count, total);
            Assert.Equal(20, page1.Count);
            var ids = page1.Select(h => h.Id).ToArray();
            Assert.Equal(ids.OrderByDescending(id => id), ids);

            var (page2, total2) = await history_repo.GetAllHistory(null, null, "AllH", 2, 20);
            Assert.Equal(total, total2);
            Assert.Equal(7, page2.Count);
            Assert.True(page2[0].Id < page1[^1].Id);

            // the search matches the description and the value columns (Docs/48 D4)
            Assert.Single((await history_repo.GetAllHistory(null, null, "uniq-desc-token", 1, 20)).Rows);
            Assert.Single((await history_repo.GetAllHistory(null, null, "uniq-value-token", 1, 20)).Rows);

            // the target user's username is a searchable column too (join)
            var by_user = (await history_repo.GetAllHistory(null, null, "User99", 1, 20)).Rows;
            Assert.Contains(by_user, h => h.Title == "AllHDesc");

            // the date window applies on top of the search
            Assert.Equal(0, (await history_repo.GetAllHistory(now, null, "AllH", 1, 20)).TotalCount);
            Assert.Equal(rows.Count,
                (await history_repo.GetAllHistory(now.AddDays(-2), null, "AllH", 1, 20)).TotalCount);
        }
        finally
        {
            await history_repo.Delete(rows);
        }
    }

    private static HistoryEntity NewHistory(int target, string title, DateTime created, string value = "Value",
        string description = "Description") => new()
    {
        Category = EventCategory.Renewal,
        Description = description,
        Title = title,
        Type = EventType.Success,
        Value = value,
        Price = 1200,
        Target = target,
        Created = created,
    };

    /// <summary>
    /// A whole-second clock reading. <c>History.Created</c> is a SQL <c>DATETIME</c> (1/300 s),
    /// which rounds a millisecond reading across the nearest 0.1 s boundary when the
    /// millisecond part is 97–99 — and the comparison below works at that boundary, so a
    /// millisecond-truncated reading failed about once in a few hundred runs. A whole second
    /// round-trips exactly.
    /// </summary>
    private static DateTime WholeSecond => new(DateTime.Now.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);

    private static void AssertHistories(HistoryEntity[] saved, Dictionary<string, HistoryEntity> loaded)
    {
        saved.Foreach(source =>
        {
            Assert.True(loaded.TryGetValue(source.Title, out var target));
            Assert.Equal(source.Category, target.Category);
            Assert.Equal(source.Description, target.Description);
            Assert.Equal(source.Title, target.Title);
            Assert.Equal(source.Type, target.Type);
            Assert.Equal(source.Value, target.Value);
            Assert.Equal(source.Price, target.Price);
            Assert.Equal(source.Target, target.Target);
            Assert.Equal(source.Created.Ticks / 1000000, target.Created.Ticks / 1000000);
        });
    }
}