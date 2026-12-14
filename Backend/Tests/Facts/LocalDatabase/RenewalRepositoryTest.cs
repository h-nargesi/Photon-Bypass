using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-SQL regression test for the latest-renewal lookup used by the x-ui
/// collector on every cycle (Docs/14 M31): the ROW_NUMBER rewrite must return
/// exactly one row per account — the newest by identity.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class RenewalRepositoryTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "RenewalLatest";

    [Fact]
    public async Task GetLatestByAccountIds_ReturnsNewestRenewalPerAccount()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();

        var accounts = await vpn_repo.GetAccountIdByUsername(["RenewA", "RenewB"]);
        var renew_a = accounts["RenewA"];
        var renew_b = accounts["RenewB"];

        var result = await renewal_repo.GetLatestByAccountIds([renew_a, renew_b, 99001]);

        result.Keys.Should().BeEquivalentTo([renew_a, renew_b]);

        // RenewA has a history: only the newest renewal comes back
        result[renew_a].Comment.Should().Be("T-renew-a-new");
        result[renew_a].SimultaneousUser.Should().Be(2);

        result[renew_b].Comment.Should().Be("T-renew-b-only");

        (await renewal_repo.GetLatestByAccountIds([])).Should().BeEmpty();
    }

    [Fact]
    public async Task GetFirstTrafficSessionStarts_UsesTheEarliestPostPurchaseSession()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();
        var traffic_repo = scope.ServiceProvider.GetRequiredService<ITrafficDataRepository>();

        var user = new PanelUserEntity
        {
            Username = "FirstSessionOwner",
            Password = PasswordHasher.Hash("password"),
        };
        await user_repo.Save(user);

        var realm = new RealmEntity { Name = "FirstSessRealm" };
        await realm_repo.Save(realm);

        var server = new ServerEntity
        {
            RealmId = realm.Id,
            IpAddress = "10.10.10.10",
            Name = "FirstSessionNas",
            DomainName = "firstsessionnas",
            CapacityBytes = 1_073_741_824,
        };
        await server_repo.Save(server);

        var account = new VpnAccountEntity
        {
            UserId = user.Id,
            RealmId = realm.Id,
            Username = "FirstSessionVpn",
            VpnPassword = "vpn",
        };
        await vpn_repo.Save(account);

        var debit = new WalletEntity
        {
            UserId = user.Id,
            Amount = 100,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "FirstSessionDebit",
        };
        await wallet_repo.Save(debit);

        var created = DateTime.Now.AddDays(-50);
        var first_session = created.AddDays(1);
        var renewal = new RenewalEntity
        {
            VpnAccountId = account.Id,
            WalletDebit = debit.Id,
            TimeLimitInDays = 30,
            FirstAuth = true,
            Created = created,
        };
        await renewal_repo.Save(renewal);

        await traffic_repo.Save(
        [
            new TrafficDataEntity
            {
                VpnAccountId = account.Id,
                NasId = server.Id,
                SessionId = "fa-before-purchase",
                StartSession = created.AddMinutes(-1),
                DataIn = 1,
                DataOut = 1,
            },
            new TrafficDataEntity
            {
                VpnAccountId = account.Id,
                NasId = server.Id,
                SessionId = "fa-first-zero-traffic",
                StartSession = first_session,
                DataIn = 0,
                DataOut = 0,
            },
            new TrafficDataEntity
            {
                VpnAccountId = account.Id,
                NasId = server.Id,
                SessionId = "fa-later-reconnect",
                StartSession = created.AddDays(20),
                DataIn = 1,
                DataOut = 1,
            },
        ]);

        var starts = await renewal_repo.GetFirstTrafficSessionStarts([renewal.Id, 999_999]);

        starts.Should().ContainSingle().And.ContainKey(renewal.Id);
        starts[renewal.Id].Should().BeCloseTo(first_session, TimeSpan.FromMilliseconds(10));
        (await renewal_repo.GetFirstTrafficSessionStarts([])).Should().BeEmpty();
    }

    [Fact]
    public async Task GetLatestByAccountIds_BurstRate_RoundTrips()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();

        var user = new PanelUserEntity
        {
            Username = "BurstRn",
            Password = PasswordHasher.Hash("password"),
        };
        await user_repo.Save(user);

        var realm = new RealmEntity { Name = "BurstRnRealm" };
        await realm_repo.Save(realm);

        var account = new VpnAccountEntity
        {
            UserId = user.Id,
            RealmId = realm.Id,
            Username = "BurstRnVpn",
            VpnPassword = "vpn",
        };
        await vpn_repo.Save(account);

        var debit = new WalletEntity
        {
            UserId = user.Id,
            Amount = 500,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = "BurstRn-debit",
        };
        await wallet_repo.Save(debit);

        // the burst column (Docs/37): a TINYINT NULL that must survive the
        // round trip — NULL meaning no burst
        await renewal_repo.Save(new RenewalEntity
        {
            VpnAccountId = account.Id,
            SimultaneousUser = 2,
            TimeLimitInDays = 30,
            RateLimitInMeg = 4,
            RateLimitBurstInMeg = 8,
            WalletDebit = debit.Id,
        });

        var latest = (await renewal_repo.GetLatestByAccountIds([account.Id]))[account.Id];

        latest.RateLimitInMeg.Should().Be(4);
        latest.RateLimitBurstInMeg.Should().Be(8);
    }

    [Fact]
    public async Task Search_SortsEveryColumn_WithNullAsTheLargestLimit()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();
        var rows = await SeedReportRowsAsync(scope, "RptSortA");

        // NULL is unlimited: on every limit column it sorts before any number
        var by_connections = await renewal_repo.Search(rows.Username, "connections", 200);

        by_connections.Should().HaveCount(3);
        by_connections[0].Id.Should().Be(rows.Limited);
        by_connections[0].Connections.Should().BeNull();
        by_connections[0].TrafficBytes.Should().Be(100 * StaticValues.BytesInGigLong);
        by_connections[1].Connections.Should().Be(2);
        by_connections[2].Connections.Should().Be(1);

        var by_days = await renewal_repo.Search(rows.Username, "days", 200);

        by_days.Take(2).Should().OnlyContain(row => row.Days == null);
        by_days[2].Id.Should().Be(rows.Limited);
        by_days[2].Days.Should().Be(30);

        var by_traffic = await renewal_repo.Search(rows.Username, "traffic", 200);

        by_traffic.Take(2).Should().OnlyContain(row => row.TrafficBytes == null);
        by_traffic[2].Id.Should().Be(rows.Limited);

        (await renewal_repo.Search(rows.Username, "bandwidth", 200)).Should().OnlyContain(row => row.Bandwidth == null);

        // the price is the wallet debit the renewal points at
        var by_price = await renewal_repo.Search(rows.Username, "price", 200);

        by_price.Should().HaveCount(3).And.OnlyContain(row => row.Price == 500);

        // an unknown sort key falls back to newest first
        var newest = await renewal_repo.Search(rows.Username, "bogus", 200);

        newest[0].Id.Should().Be(rows.Limited);
        newest[0].Created.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(5));

        // TOP is clamped to at least one row
        (await renewal_repo.Search(rows.Username, null, 0)).Should().ContainSingle();
    }

    [Fact]
    public async Task Search_FiltersByUsername_AndEscapesTheLikeWildcards()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();
        var rows = await SeedReportRowsAsync(scope, "RptSortB");

        // containment, case-insensitive, trimmed
        var found = await renewal_repo.Search("  rptsortb ", null, 200);

        found.Should().HaveCount(3);
        found.Should().OnlyContain(row => row.Username == rows.Username);

        // a wildcard typed by the administrator matches nothing literally
        (await renewal_repo.Search("%", null, 200)).Should().BeEmpty();
        (await renewal_repo.Search("rptsortb_", null, 200)).Should().BeEmpty();
    }

    private sealed record ReportRows(string Username, int Limited);

    /// <summary>
    /// The catalog is shared by the class: every test seeds its own user and
    /// account under a unique name and reads them back through the username
    /// filter. Renewals are seeded oldest first: 1 user, 2 users, then a
    /// fully limited plan; all share one 500 debit.
    /// </summary>
    private static async Task<ReportRows> SeedReportRowsAsync(IServiceScope scope, string tag)
    {
        var user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var realm_repo = scope.ServiceProvider.GetRequiredService<IRealmRepository>();
        var vpn_repo = scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var renewal_repo = scope.ServiceProvider.GetRequiredService<IRenewalRepository>();

        var mobile_suffix = Math.Abs(tag.GetHashCode(StringComparison.Ordinal)) % 10_000_000;

        var user = new PanelUserEntity
        {
            Username = tag,
            Password = PasswordHasher.Hash("password"),
            Email = tag.ToLowerInvariant() + "@mail.com",
            Mobile = "+98912" + mobile_suffix.ToString("D7"),
        };

        await user_repo.Save(user);

        var realm = new RealmEntity { Name = tag + "Realm" };

        await realm_repo.Save(realm);

        var account = new VpnAccountEntity
        {
            UserId = user.Id,
            RealmId = realm.Id,
            Username = tag + "Vpn",
            VpnPassword = "vpn",
        };

        await vpn_repo.Save(account);

        var debit = new WalletEntity
        {
            UserId = user.Id,
            Amount = 500,
            Direction = BalanceDirection.Debit,
            Status = BalanceStatus.Completed,
            Description = tag + "-debit",
        };

        await wallet_repo.Save(debit);

        await renewal_repo.Save(new RenewalEntity { VpnAccountId = account.Id, SimultaneousUser = 1, WalletDebit = debit.Id });
        await renewal_repo.Save(new RenewalEntity { VpnAccountId = account.Id, SimultaneousUser = 2, WalletDebit = debit.Id });

        // unlimited connections, 100 GB, 30 days
        var limited = new RenewalEntity
        {
            VpnAccountId = account.Id,
            SimultaneousUser = null,
            TrafficLimit = 100 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
            WalletDebit = debit.Id,
        };

        await renewal_repo.Save(limited);

        return new ReportRows(account.Username, limited.Id);
    }
}
