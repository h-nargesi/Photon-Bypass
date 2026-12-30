using FluentAssertions;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Billing;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Wallet history access (Docs/20 phase 3): the access matrix (owner with
/// AllowSelfService or admin — a manager never reads a subordinate's wallet)
/// and the paging shape. The money itself moved to the invoice-backed
/// postings (Docs/51 §1.2–§1.5); the free adjustment is gone (§1.9).
/// </summary>
public class WalletApplicationTest : UnitLevelServiceInitializer
{
    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
    }

    [Fact]
    public async Task GetHistory_AccessMatrix()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IWalletApplication>();

        // self view of an independent customer
        job_context.InjectJobContext(4, "User4", "User4");
        (await application.GetHistory(1)).Code.Should().Be(200);

        // self view of a dependent account
        job_context.InjectJobContext(11, "DependentUser11", "DependentUser11");
        (await Assert.ThrowsAsync<UserException>(() => application.GetHistory(1)))
            .HttpCode.Should().Be(403);

        // on-behalf view of a plain user
        job_context.InjectJobContext(4, "User4", "User2");
        (await Assert.ThrowsAsync<UserException>(() => application.GetHistory(1)))
            .HttpCode.Should().Be(403);

        // on-behalf view of a manager over its own subordinate: still refused (Docs/20 §3)
        account_moq.Data["User5"].Type = PanelUserType.Manager;
        job_context.InjectJobContext(5, "User5", "User6");
        (await Assert.ThrowsAsync<UserException>(() => application.GetHistory(1)))
            .HttpCode.Should().Be(403);

        // on-behalf view of the admin
        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User2");
        (await application.GetHistory(1)).Code.Should().Be(200);
    }

    [Fact]
    public async Task GetHistory_PagingNewestFirstWithActorNames()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var application = scope.ServiceProvider.GetRequiredService<IWalletApplication>();

        account_moq.Data["User99"].Type = PanelUserType.Admin;
        job_context.InjectJobContext(99, "User99", "User4");

        wallet_moq.Data[4] = Enumerable.Range(1, 25).Select(i => new WalletEntity
        {
            Id = i,
            UserId = 4,
            Amount = 10 * i,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = $"row {i}",
            ActorId = i % 2 == 0 ? 99 : null,
        }).ToList();

        var first = (await application.GetHistory(1)).Data!;

        Assert.Equal(25, first.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(20, first.Items.Count);
        Assert.Equal(25, first.Items[0].Id); // newest first
        Assert.Equal(6, first.Items[^1].Id);

        var admin_row = first.Items.Single(i => i.Id == 24);
        Assert.Equal("User99", admin_row.Actor);
        Assert.Null(first.Items.Single(i => i.Id == 23).Actor);

        var second = (await application.GetHistory(2)).Data!;

        Assert.Equal(5, second.Items.Count);
        Assert.Equal(5, second.Items[0].Id);
        Assert.Equal(1, second.Items[^1].Id); // oldest row closes the last page

        await Assert.ThrowsAsync<UserException>(() => application.GetHistory(0));
    }
}
