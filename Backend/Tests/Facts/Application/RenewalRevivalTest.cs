using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.Application;

/// <summary>
/// Docs/31 D3 — revival: a Deactivated (abandoned) account is renewable
/// again. The settlement reactivates it through the CAS status move and
/// re-provisions it on the data-plane like any renewal; the suspended and
/// debt-blocked refusals are untouched.
/// </summary>
public class RenewalRevivalTest : UnitLevelServiceInitializer
{
    private static VpnAccountEntity? synced_account;
    private static VpnAccountEntity? migrated_account;

    private readonly Mock<IAccountRadiusSyncService> radius_moq = CreateRadiusMoq();

    public RenewalRevivalTest()
    {
        synced_account = null;
        migrated_account = null;
    }

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddLazyTransient(provider => radius_moq.Object);
    }

    [Fact]
    public async Task Settlement_RevivesADeactivatedAccount()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();

        // the abandonment lifecycle deactivated this account after its plan
        // ran out (40 idle days — stale, so the realm rides the action)
        var account = vpn_account_moq.Data.First(row => row.Username == "User2");
        account.Status = VpnAccountStatus.Deactivated;

        var cas_moves = new List<(IEnumerable<int> Ids, VpnAccountStatus From, VpnAccountStatus To)>();
        vpn_account_moq.OnSetStatusFrom += (ids, from, to) => cas_moves.Add((ids, from, to));

        // replay path: payer 99 buys a 25G/2u plan for target User2
        job_context.InjectJobContext(99, "User99", "User2");
        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 904,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>()
            .Setup(repository => repository.GetPlanState(2))
            .ReturnsAsync(new PlanStateEntity
            {
                Id = 2,
                Username = "User2",
                Status = VpnAccountStatus.Deactivated,
                SimultaneousUser = 1,
                RealmId = 1,
                TrafficLimit = 25 * StaticValues.BytesInGigLong,
                TimeLimitInDays = 120,
                LastConnectTime = DateTime.Now.AddDays(-40),
                ExpirationDate = DateTime.Now.AddDays(-1),
                TrafficLeft = 0,
            });

        const string action = "User2t|2u|120d|25g|1r";

        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7061,
            UserId = 99,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 120 روزه و 2 کاربره",
            TotalPrice = 130,
            Payable = 130,
            Action = action,
        });

        var result = await plan_app.SettlePurchase(99, 1, action, 7061);

        result.Code.Should().BeInRange(200, 299);

        // the account left Deactivated behind — through the CAS move, never
        // a blind overwrite
        account.Status.Should().Be(VpnAccountStatus.Active);
        cas_moves.Should().Contain(move =>
            move.Ids.Contains(2) && move.From == VpnAccountStatus.Deactivated && move.To == VpnAccountStatus.Active);

        // the stale path migrated the account to the chosen realm and
        // re-provisioned it there (SyncUserAndActive runs inside the migration)
        migrated_account.Should().NotBeNull();
        migrated_account!.Status.Should().Be(VpnAccountStatus.Active);
        migrated_account!.RealmId.Should().Be(1);
    }

    [Fact]
    public async Task Settlement_NonStaleDeactivatedAccount_RevivesInPlace()
    {
        using var scope = App.Services.CreateScope();
        var job_context = scope.ServiceProvider.GetRequiredService<IJobContext>();
        var plan_app = scope.ServiceProvider.GetRequiredService<IPlanApplication>();
        var wallet_moq = scope.ServiceProvider.GetRequiredService<WalletRepositoryMoq>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();

        // freshly deactivated by an admin, recent activity: no realm choice
        // needed — the settlement revives in place through SyncUserAndActive
        var account = vpn_account_moq.Data.First(row => row.Username == "User2");
        account.Status = VpnAccountStatus.Deactivated;

        job_context.InjectJobContext(99, "User99", "User2");
        wallet_moq.Data[99] =
        [
            new WalletEntity
            {
                Id = 905,
                UserId = 99,
                Amount = 1500,
                Direction = BalanceDirection.Credit,
                Status = BalanceStatus.Completed,
                Description = "seed",
            },
        ];

        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>()
            .Setup(repository => repository.GetPlanState(2))
            .ReturnsAsync(new PlanStateEntity
            {
                Id = 2,
                Username = "User2",
                Status = VpnAccountStatus.Deactivated,
                SimultaneousUser = 1,
                RealmId = 1,
                TrafficLimit = 25 * StaticValues.BytesInGigLong,
                TimeLimitInDays = 120,
                LastConnectTime = DateTime.Now.AddDays(-1),
                ExpirationDate = DateTime.Now.AddDays(-1),
                TrafficLeft = 0,
            });

        const string action = "User2t|2u|120d|25g";

        scope.ServiceProvider.GetRequiredService<InvoiceRepositoryMoq>().Data.Add(new InvoiceEntity
        {
            Code = 7062,
            UserId = 99,
            VpnAccountId = 2,
            Kind = InvoiceKind.Plan,
            Title = "25 گیگی و 120 روزه و 2 کاربره",
            TotalPrice = 130,
            Payable = 130,
            Action = action,
        });

        var result = await plan_app.SettlePurchase(99, 1, action, 7062);

        result.Code.Should().BeInRange(200, 299);

        account.Status.Should().Be(VpnAccountStatus.Active);

        // the re-provisioning saw the revived status, not Deactivated
        synced_account.Should().NotBeNull();
        synced_account!.Status.Should().Be(VpnAccountStatus.Active);
    }

    private static Mock<IAccountRadiusSyncService> CreateRadiusMoq()
    {
        var moq = new Mock<IAccountRadiusSyncService>();

        moq.Setup(x => x.SyncUserAndActive(It.IsAny<VpnAccountEntity>(), It.IsAny<RenewalEntity>()))
            .Callback<VpnAccountEntity, RenewalEntity>((account, _) => synced_account = account)
            .Returns(Task.CompletedTask);

        moq.Setup(x => x.MigrateUserRealm(It.IsAny<VpnAccountEntity>(), It.IsAny<int>(), It.IsAny<RenewalEntity>()))
            .Callback<VpnAccountEntity, int, RenewalEntity>((account, new_realm, _) =>
            {
                account.RealmId = new_realm; // the real service pins the new realm
                migrated_account = account;  // migration path: SyncUserAndActive runs inside it
                synced_account = account;
            })
            .Returns(Task.CompletedTask);

        return moq;
    }
}
