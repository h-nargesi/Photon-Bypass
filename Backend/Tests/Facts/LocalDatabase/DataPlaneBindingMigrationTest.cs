using Dapper;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the Docs/50 phase-6 anchor move: the D11 anchor phase of the
/// shipped <c>DataPlaneBinding.sql</c> copies each account's LATEST renewal anchor into a
/// binding row — idempotently, never overwriting a binding this release already wrote, and
/// leaving accounts without an anchor alone — and the repository round-trips one binding per
/// account (identity insert, update, batch read). The class uses a private catalog (the
/// <c>AccountPrefixMigrationTest</c> pattern).
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class DataPlaneBindingMigrationTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "PlaneBindingMigration";

    private static string Password => PhotonBypass.Tools.PasswordHasher.Hash("Passw0rd1");

    [Fact]
    public async Task AnchorCopy_AndRepositoryRoundTrip()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;

        async Task RunShippedScript()
        {
            // the shipped script, exactly as deploy.sh runs it (Register above already ran
            // it once on the fresh catalog, before any renewal existed)
            var structure_dir = LocalDatabaseInitializer.ResolveSqlDirectory(
                provider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]);

            var script = DatabaseScriptPrepare.ReplaceDatabaseName(TestPackage,
                [await File.ReadAllTextAsync(Path.Combine(structure_dir, "DataPlaneBinding.sql"))])[0];

            foreach (var batch in script.Split("GO").Where(batch => !string.IsNullOrWhiteSpace(batch)))
            {
                await connection.ExecuteAsync(batch);
            }
        }

        var polled = DateTime.Now.AddHours(-1);
        var expiry = DateTime.Now.AddDays(20);

        // --- a pre-phase account: two renewals carry the anchor columns
        var account_id = await connection.ExecuteScalarAsync<int>("""
            insert into Realm (Name) values ('AnchorRealm');

            declare @realm_id int = scope_identity();

            insert into PanelUser (Username, Password, [Type]) values ('AnchorOwner', @password, 1);

            declare @user_id int = scope_identity();

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            values (@user_id, @realm_id, 'AnchorOwner', 'vpn', 0);

            select scope_identity();
            """, new { password = Password });

        await connection.ExecuteAsync("""
            insert into Wallet (UserId, Amount, Direction, [Status], Description)
            select Id, 100, 1, 2, 'anchor-debit'
            from PanelUser where Username = 'AnchorOwner';

            insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, LastSeenCounter, LastPollTime, TrafficUsed, ExpirationDate, WalletDebit)
            values (@account_id, 1073741824, 30, 5000, @polled, 5000, @expiry,
                    (select top 1 Id from Wallet where Description = 'anchor-debit'));

            insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, LastSeenCounter, LastPollTime, TrafficUsed, ExpirationDate, WalletDebit)
            values (@account_id, 1073741824, 30, 9000, @polled, 9000, @expiry,
                    (select top 1 Id from Wallet where Description = 'anchor-debit'));
            """, new { account_id, polled, expiry });

        await RunShippedScript();

        // --- the anchor phase: exactly one binding, from the LATEST renewal
        var repo = provider.GetRequiredService<IDataPlaneBindingRepository>();

        var binding = await repo.GetByAccount(account_id);

        binding.Should().NotBeNull();
        binding!.CounterAnchor.Should().Be(9000);
        binding.LastPollAt.Should().BeCloseTo(polled, TimeSpan.FromSeconds(1));

        // --- the repository's update path and the batch read
        binding.CounterAnchor = 9500;
        binding.LastPollAt = DateTime.Now;

        await repo.Save(binding);

        var batch_read = await repo.GetByAccountIds([account_id]);

        batch_read.Should().ContainSingle();
        batch_read[account_id].CounterAnchor.Should().Be(9500);

        // --- an account whose renewal never carried an anchor
        var account_without_anchor = await connection.ExecuteScalarAsync<int>("""
            insert into PanelUser (Username, Password, [Type]) values ('NoAnchorUser', @password, 1);

            declare @user_id int = scope_identity();

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            values (@user_id, (select top 1 Id from Realm where Name = 'AnchorRealm'), 'NoAnchorUser', 'vpn', 0);

            declare @account_id int = scope_identity();

            insert into Wallet (UserId, Amount, Direction, [Status], Description)
            values (@user_id, 100, 1, 2, 'no-anchor-debit');

            insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, TrafficUsed, ExpirationDate, WalletDebit)
            values (@account_id, 1073741824, 30, 0, @expiry, scope_identity());

            select @account_id;
            """, new { password = Password, expiry });

        // re-running the batch (the production pattern: every release re-applies it) copies
        // the new account nothing — and does not drag the first binding back to 9000
        await RunShippedScript();

        (await repo.GetByAccount(account_without_anchor)).Should().BeNull();

        var kept = await repo.GetByAccount(account_id);

        kept!.CounterAnchor.Should().Be(9500, "a binding this release already wrote is never re-copied");

        (await connection.ExecuteScalarAsync<int>("select count(*) from DataPlaneBinding"))
            .Should().Be(1);

        // --- the insert path: a binding this release creates on a first poll or push
        // (identity key — unlike AccountEntitlement, whose id is the account id)
        var created = new DataPlaneBindingEntity
        {
            AccountId = account_without_anchor,
            ServerId = 50,
            CounterAnchor = 42,
            LastPollAt = DateTime.Now,
        };

        await repo.Save(created);

        created.Id.Should().BeGreaterThan(0);

        var read_back = await repo.GetByAccount(account_without_anchor);

        read_back!.Id.Should().Be(created.Id);
        read_back.ServerId.Should().Be(50);
        read_back.CounterAnchor.Should().Be(42);

        // and the second save updates that row instead of adding a twin
        read_back.CounterAnchor = 43;

        await repo.Save(read_back);

        (await repo.GetByAccountIds([account_id, account_without_anchor]))
            .Should().HaveCount(2)
            .And.ContainKey(account_without_anchor)
            .WhoseValue.CounterAnchor.Should().Be(43);
    }
}
