using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Sessions are closed after a renewal only when a limited connection count
/// shrinks (Docs/29): an unlimited plan on either side has no count to compare.
/// </summary>
public class RenewalConnectionCloseTest : UnitLevelServiceInitializer
{
    private const string Target = "User2";

    private readonly Mock<ISessionRadiusSyncService> session_moq = new();

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddLazyTransient(provider => session_moq.Object);
    }

    [Fact]
    public async Task SmallerConnectionCount_ClosesTheSessions()
    {
        var renewal = await SettleAsync(current_users: 3, quote_users: 2);

        Assert.Equal((byte?)2, renewal.SimultaneousUser);
        session_moq.Verify(x => x.CloseConnectionByUsername(It.IsAny<int?>(), It.Is<string>(user => user == Target)), Times.Once);
    }

    [Fact]
    public async Task UnlimitedNewPlan_KeepsTheSessions()
    {
        var renewal = await SettleAsync(current_users: 3, quote_users: null);

        Assert.Null(renewal.SimultaneousUser);
        session_moq.Verify(x => x.CloseConnectionByUsername(It.IsAny<int?>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task UnlimitedPreviousPlan_KeepsTheSessions()
    {
        var renewal = await SettleAsync(current_users: null, quote_users: 2);

        Assert.Equal((byte?)2, renewal.SimultaneousUser);
        session_moq.Verify(x => x.CloseConnectionByUsername(It.IsAny<int?>(), It.IsAny<string>()), Times.Never);
    }

    private async Task<RenewalEntity> SettleAsync(byte? current_users, byte? quote_users)
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        provider.GetRequiredService<PlanStateRepositoryMoq>()
            .Setup(repo => repo.GetPlanState(2))
            .ReturnsAsync(new PlanStateEntity
            {
                Id = 2,
                Username = Target,
                Status = VpnAccountStatus.Active,
                SimultaneousUser = current_users,
                RealmId = 1,
                TrafficLimit = 25 * StaticValues.BytesInGigLong,
                TimeLimitInDays = 30,
                // Docs/50 D6: a QUEUED grant's connection count applies when it
                // runs — the closing test needs the new grant to become the head,
                // so the timeline's current grant has already ended
                ExpirationDate = DateTime.Now.AddDays(-5),
            });

        provider.GetRequiredService<RenewalRepositoryMoq>()
            .Setup(repo => repo.GetTimelineByAccount(2))
            .ReturnsAsync([new RenewalEntity
            {
                Id = 900,
                VpnAccountId = 2,
                SimultaneousUser = current_users,
                TimeLimitInDays = 30,
                TrafficLimit = 25 * StaticValues.BytesInGigLong,
                ExpirationDate = DateTime.Now.AddDays(-5),
                WalletDebit = 90001,
                Created = DateTime.Now.AddDays(-35),
            }]);

        provider.GetRequiredService<IJobContext>().InjectJobContext(2, Target, Target);

        provider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7100,
            UserId = 2,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 30 روزه",
            TotalPrice = 120,
            Payable = 120,
            Action = $"{Target}t",
            PlanId = 1,
            QuoteUsers = quote_users,
            QuoteDays = 30,
            QuoteTraffic = 25 * StaticValues.BytesInGigLong,
        });

        var result = await provider.GetRequiredService<IPlanApplication>().SettlePurchase(2, null, $"{Target}t", 7100);

        result.Code.Should().Be(200);

        return provider.GetRequiredService<RenewalRepositoryMoq>().Data.MaxBy(r => r.Id)!;
    }
}
