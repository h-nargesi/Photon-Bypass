using FluentAssertions;
using PhotonBypass.Application.Account;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

public class AccountAppTest : UnitLevelServiceInitializer
{
    [Fact]
    public async Task GetUser_ValidUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var result = await account_app.GetUser("User99");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal("User99", result.Data.Username);

        // Docs/24 D6: every account row carries the customer-facing realm title
        var account = Assert.Single(result.Data.Accounts);
        Assert.Equal("سرور تست ۱", account.RealmTitle);

        // Docs/44: the targetArea entries carry the namespace root — the
        // on-behalf first-purchase form renders it as its prepend
        Assert.Equal("User99", result.Data.TargetArea["User99"].AccountPrefix);
        Assert.Equal("DependentUser11", result.Data.TargetArea["DependentUser11"].AccountPrefix);
    }

    [Fact]
    public async Task GetUser_InvalidUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var func = () => account_app.GetUser("Invalid username");

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task GetFullInfo_ValidUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var result = await account_app.GetFullInfo("User99");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal("User99", result.Data.Username);
    }

    [Fact]
    public async Task GetFullInfo_InvalidUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var func = () => account_app.GetFullInfo("Invalid username");

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task EditUser_ValidUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();
        var result = await account_app.EditUser("User99", new EditUserModel
        {
            Firstname = nameof(EditUserModel.Firstname),
            Lastname = nameof(EditUserModel.Lastname),
            Email = "mail@google.com",
            Mobile = "+989315735625",
        });

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        // no job context → no actor → no audit row (IDEAS 5 D8)
        Assert.Empty(history_moq.Data);
    }

    [Fact]
    public async Task EditUser_ByAnotherUser_WritesManagementHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var account_app = provider.GetRequiredService<IAccountApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        provider.GetRequiredService<IJobContext>().InjectJobContext(5, "User5", "User6");

        var result = await account_app.EditUser("User6", new EditUserModel
        {
            Firstname = "Edited",
            Lastname = "ByManager",
            Email = "user6@gmail.com",
            Mobile = "+989160000006",
        });

        Assert.Equal(2, result.Code / 100);

        // IDEAS 5 D8: a management edit is audited on the target like every
        // other management operation (the mock ignores the issuer name)
        var row = history_moq.Data.Should().ContainSingle().Which;
        row.Target.Should().Be(account_moq.Data["User6"].Id);
        row.Title.Should().Be("مدیریت");
        row.Category.Should().Be(EventCategory.Action);
    }

    [Fact]
    public async Task EditUser_SelfEdit_WritesNoHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var account_app = provider.GetRequiredService<IAccountApplication>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        provider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User99");

        var result = await account_app.EditUser("User99", new EditUserModel
        {
            Firstname = "Self",
            Lastname = "Edited",
            Email = "user1@gmail.com",
            Mobile = "+989113456789",
        });

        Assert.Equal(2, result.Code / 100);

        // the self-service path stays history-free as today
        Assert.Empty(history_moq.Data);
    }

    [Fact]
    public async Task EditUser_InactiveUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var func = () => account_app.EditUser("InactiveUser7", new EditUserModel
        {
            Firstname = nameof(EditUserModel.Firstname),
            Lastname = nameof(EditUserModel.Lastname),
            Email = nameof(EditUserModel.Email),
            Mobile = nameof(EditUserModel.Mobile),
        });

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task EditUser_InvalidUser()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var func = () => account_app.EditUser("Invalid username", new EditUserModel());

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task ChangePassword_UnknownAccount()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var func = () => account_app.ChangePassword("Invalid username", string.Empty, string.Empty);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task ChangePassword_InactiveAccount()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var func = () => account_app.ChangePassword("InactiveUser7", string.Empty, string.Empty);

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task ChangePassword_BadPassword()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var func = () => account_app.ChangePassword("User99", "xyz", "NewPassw0rd");

        await func.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task ChangePassword_OK()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();

        var result = await account_app.ChangePassword("User99", "abc", "NewPassw0rd");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task CreateTelegramLink_IssuesAOneTimeCodeAndRetiresThePendingOnes()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var link_moq = scope.ServiceProvider.GetRequiredService<TelegramLinkRepositoryMoq>();

        var expired_account_ids = new List<int>();
        link_moq.OnExpireActiveCodes += expired_account_ids.Add;

        var result = await account_app.CreateTelegramLink("User99");

        Assert.Equal(2, result.Code / 100);
        result.Data.Should().NotBeNull();
        result.Data!.Code.Should().NotBeNullOrEmpty();
        result.Data.Code.Length.Should().BeLessThanOrEqualTo(64,
            "the Telegram start parameter is capped at 64 URL-safe characters");
        result.Data.Connected.Should().BeFalse();

        expired_account_ids.Should().BeEquivalentTo([account_repo_moq.Data["User99"].Id]);

        // only the newest code can bind: the previous one is consumed/dead
        var newest = await link_moq.Object.Consume(result.Data.Code!);
        newest.Should().NotBeNull();
        newest!.UserId.Should().Be(account_repo_moq.Data["User99"].Id);
        newest.ExpireDate.Should().BeAfter(DateTime.Now);
    }

    [Fact]
    public async Task CreateTelegramLink_AlreadyConnected_ReturnsTheStateWithoutACode()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var link_moq = scope.ServiceProvider.GetRequiredService<TelegramLinkRepositoryMoq>();

        account_repo_moq.Data["User99"].TelegramChatId = 555;

        var added_codes = 0;
        link_moq.OnAddCode += _ => added_codes++;

        var result = await account_app.CreateTelegramLink("User99");

        Assert.Equal(2, result.Code / 100);
        result.Data!.Connected.Should().BeTrue();
        result.Data.Code.Should().BeNull();
        added_codes.Should().Be(0);
    }

    [Fact]
    public async Task GetTelegramLinkStatus_ReflectsTheChatBinding()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        (await account_app.GetTelegramLinkStatus("User99")).Data!.Connected.Should().BeFalse();

        account_repo_moq.Data["User99"].TelegramChatId = 555;

        (await account_app.GetTelegramLinkStatus("User99")).Data!.Connected.Should().BeTrue();
    }

    [Fact]
    public async Task DisconnectTelegram_ClearsTheChat()
    {
        using var scope = App.Services.CreateScope();
        var account_app = scope.ServiceProvider.GetRequiredService<IAccountApplication>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        account_repo_moq.Data["User99"].TelegramChatId = 555;

        var result = await account_app.DisconnectTelegram("User99");

        Assert.Equal(2, result.Code / 100);
        account_repo_moq.Data["User99"].TelegramChatId.Should().BeNull();
    }

    [Fact]
    public async Task GetAllHistory_IsAdminOnly()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var account_app = provider.GetRequiredService<IAccountApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        history_moq.Data.Add(new HistoryEntity
        {
            Id = 1,
            Target = account_moq.Data["User2"].Id,
            Category = EventCategory.Security,
            Type = EventType.Information,
            Title = "امنیت",
        });

        // a plain customer (Docs/43 D2)
        provider.GetRequiredService<IJobContext>().InjectJobContext(4, "User4", "User4");
        (await Assert.ThrowsAsync<UserException>(() => account_app.GetAllHistory(1, null, null, null)))
            .HttpCode.Should().Be(403);

        // a manager is below the admin rung as well
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        provider.GetRequiredService<IJobContext>().InjectJobContext(5, "User5", "User5");
        (await Assert.ThrowsAsync<UserException>(() => account_app.GetAllHistory(1, null, null, null)))
            .HttpCode.Should().Be(403);

        // the admin passes
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        provider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User99");
        (await account_app.GetAllHistory(1, null, null, null)).Code.Should().Be(200);

        // page validation mirrors the wallet history (Docs/43 D5)
        await Assert.ThrowsAsync<UserException>(() => account_app.GetAllHistory(0, null, null, null));
    }

    [Fact]
    public async Task GetAllHistory_ReturnsEveryUsersRowsWithPerRowTargetAndIssuerNames()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var account_app = provider.GetRequiredService<IAccountApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        provider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User99");

        var admin_id = account_moq.Data["User99"].Id;
        var user_id = account_moq.Data["User2"].Id;
        var inactive_id = account_moq.Data["InactiveUser7"].Id;

        history_moq.Data.AddRange(
        [
            // a row issued by the admin on User2's behalf
            new HistoryEntity
            {
                Id = 1,
                Target = user_id,
                Issuer = admin_id,
                Category = EventCategory.Transaction,
                Type = EventType.Information,
                Title = "مالی",
                Description = "رسید ثبت شد.",
            },
            // a system row (no issuer) of a deactivated user — stays visible (Docs/43 D2)
            new HistoryEntity
            {
                Id = 2,
                Target = inactive_id,
                Category = EventCategory.Security,
                Type = EventType.Information,
                Title = "امنیت",
            },
        ]);

        var result = await account_app.GetAllHistory(1, null, null, null);

        Assert.Equal(2, result.Code / 100);
        var page = result.Data!;
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
        Assert.Equal(2, page.TotalCount);

        // newest first (Id desc), with the row's own target and issuer
        var newest = page.Items[0];
        newest.Target.Should().Be("InactiveUser7");
        newest.Issuer.Should().BeNull();

        var oldest = page.Items[1];
        oldest.Target.Should().Be("User2");
        oldest.Issuer.Should().Be("User99");
        oldest.Description.Should().Be("رسید ثبت شد.");
    }

    [Fact]
    public async Task GetAllHistory_PagesNewestFirstAndAppliesTheSearch()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var account_app = provider.GetRequiredService<IAccountApplication>();
        var account_moq = provider.GetRequiredService<PanelUserRepositoryMoq>();
        var history_moq = provider.GetRequiredService<HistoryRepositoryMoq>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        provider.GetRequiredService<IJobContext>().InjectJobContext(99, "User99", "User99");

        // 25 rows: 24 ordinary + one carrying the searchable token
        history_moq.Data.AddRange(Enumerable.Range(1, 25).Select(i => new HistoryEntity
        {
            Id = i,
            Target = account_moq.Data["User2"].Id,
            Category = EventCategory.Action,
            Type = EventType.Information,
            Title = i == 25 ? "عملیات ویژه" : "عملیات",
        }));

        var first = (await account_app.GetAllHistory(1, null, null, null)).Data!;
        first.Items.Should().HaveCount(20);
        first.TotalCount.Should().Be(25);
        // Id desc: row 25 is the first of the first page
        first.Items[0].Id.Should().Be(25);

        var second = (await account_app.GetAllHistory(2, null, null, null)).Data!;
        second.Items.Should().HaveCount(5);
        second.Items[0].Id.Should().Be(5);

        // the search narrows the listing to the matching row (Docs/43 D4)
        var searched = (await account_app.GetAllHistory(1, null, null, "ویژه")).Data!;
        searched.TotalCount.Should().Be(1);
        searched.Items.Single().Id.Should().Be(25);
    }
}