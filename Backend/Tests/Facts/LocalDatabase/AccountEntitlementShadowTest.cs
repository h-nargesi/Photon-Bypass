using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Docs/50 phase 4 (shadow): the AccountEntitlement materializer against the real
/// database — the table round-trips through the repository's upsert, the timeline engine's
/// current-grant answer equals the decision source, and an unchanged pass writes nothing.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class AccountEntitlementShadowTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "EntitlementShadow";

    [Fact]
    public async Task Run_MaterializesOneRowPerAccount_ThroughTheRealPipeline()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var seeded = await SeedAccountWithPlanAsync(scope);

        var service = scope.ServiceProvider.GetRequiredService<IAccountEntitlementService>();
        await service.Run();

        var repo = scope.ServiceProvider.GetRequiredService<IAccountEntitlementRepository>();
        var rows = await repo.GetAll();

        // one row per account; the seeded account is the only one
        var row = Assert.Single(rows, candidate => candidate.Id == seeded.Account.Id);

        row.CurrentGrantId.Should().Be(seeded.Renewal.Id);
        row.EffectiveExpiry.Should().BeCloseTo(seeded.Expiration, TimeSpan.FromSeconds(1));
        // the view's answer after the §5.3 fix: band end (10) minus total usage (2)
        row.EffectiveTrafficLeft.Should().Be(8);
        row.Connections.Should().Be((byte)2);
        row.QueuedCount.Should().Be(0);
        row.TailEndAt.Should().BeCloseTo(seeded.Expiration, TimeSpan.FromSeconds(1));
        row.TailTrafficLeft.Should().Be(8);
        row.Version.Should().Be(1);

        // the upsert of the repository: an unchanged pass writes nothing
        await service.Run();

        var unchanged = (await repo.GetAll()).ToDictionary(candidate => candidate.Id);
        unchanged[seeded.Account.Id].Version.Should().Be(1);
        unchanged[seeded.Account.Id].UpdatedAt.Should().Be(row.UpdatedAt);
    }

    private sealed record Seeded(
        VpnAccountEntity Account,
        RenewalEntity Renewal,
        DateTime Expiration);

    private static async Task<Seeded> SeedAccountWithPlanAsync(IServiceScope scope)
    {
        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<ITrafficDataRepository>();

        var user = new PanelUserEntity
        {
            Username = "EntShadowOwner",
            Password = PasswordHasher.Hash("password"),
        };
        await user_repo.Save(user);

        var realm = new RealmEntity { Name = "EntShadowRealm" };
        await realm_repo.Save(realm);

        var server = new ServerEntity
        {
            RealmId = realm.Id,
            IpAddress = "10.10.10.10",
            Name = "EntShadowNas",
            DomainName = "entshadownas",
            CapacityBytes = 1_073_741_824,
            Features = ServerFeature.UserManager,
        };
        await server_repo.Save(server);

        var account = new VpnAccountEntity
        {
            UserId = user.Id,
            RealmId = realm.Id,
            Username = "EntShadowVpn",
            VpnPassword = "vpn",
        };
        await vpn_repo.Save(account);

        var debit = new WalletEntity
        {
            UserId = user.Id,
            Amount = 500,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "EntShadow-debit",
        };
        await wallet_repo.Save(debit);

        var expiration = DateTime.Now.AddDays(20);
        var renewal = new RenewalEntity
        {
            VpnAccountId = account.Id,
            SimultaneousUser = 2,
            TimeLimitInDays = 30,
            TrafficLimit = 10,
            ExpirationDate = expiration,
            WalletDebit = debit.Id,
        };
        await renewal_repo.Save(renewal);

        await traffic_repo.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = account.Id,
                NasId = server.Id,
                SessionId = "ent-shadow-session",
                StartSession = DateTime.Now.AddHours(-2),
                DataIn = 2,
                DataOut = 0,
            },
        ]);

        return new Seeded(account, renewal, expiration);
    }
}
