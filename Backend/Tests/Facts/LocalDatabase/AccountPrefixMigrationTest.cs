using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using PhotonBypass.Domain.Account;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the Docs/42 migration (Docs/09 idempotent-batch
/// pattern): the guarded add of <c>PanelUser.AccountPrefix</c> leaves existing
/// rows NULL — an admin sets a prefix per user — and the filtered unique
/// index lands after it. The test rewinds a private scenario table into its
/// pre-Docs/42 shape (the index and the column dropped, rows present) and
/// then re-runs the shipped <c>PanelUser.sql</c> — the same batch a
/// production deployment executes.
/// The schema mutation is why this class carries its own catalog: it must
/// never share one with a parallel reader of the shared DbScenario package.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class AccountPrefixMigrationTest : OutSourceLevelServiceInitializer
{
    /// <summary>Private catalog — no seed folder, the test seeds its own rows.</summary>
    private const string TestPackage = "PrefixMigration";

    [Fact]
    public async Task Column_StaysNull_AndTheIndexEnforcesUniqueness()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;

        // --- rewind: the fresh table loses the Docs/42 artifacts (the index
        // goes first — a column with an index cannot be dropped)
        await connection.ExecuteAsync("""
            drop index UK_PanelUser_AccountPrefix on PanelUser;
            alter table PanelUser drop column AccountPrefix;
            """);

        // pre-prefix rows — the script must not copy the username into the prefix
        var password = PhotonBypass.Tools.PasswordHasher.Hash("Passw0rd1");

        await connection.ExecuteAsync("""
            insert into PanelUser (Username, Password, [Type]) values
                ('mig_a', @password, 1),
                ('mig_b', @password, 1)
            """,
            new { password });

        // --- the migration: the shipped script, exactly as deploy.sh runs it
        // (the second execution of the same batch also proves its guards are
        // idempotent — Register above already ran it once on a fresh catalog)
        var structure_dir = LocalDatabaseInitializer.ResolveSqlDirectory(
            provider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]);

        var script = DatabaseScriptPrepare.ReplaceDatabaseName(TestPackage,
            [await File.ReadAllTextAsync(Path.Combine(structure_dir, "PanelUser.sql"))])[0];

        foreach (var batch in script.Split("GO").Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await connection.ExecuteAsync(batch);
        }

        // --- no backfill: existing rows stay NULL until an admin sets a prefix
        var rows = (await connection.QueryAsync<(string Username, string? Prefix)>(
                "select Username, AccountPrefix from PanelUser"))
            .ToDictionary(row => row.Username, row => row.Prefix);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Null(row.Value));

        await connection.ExecuteAsync(
            "update PanelUser set AccountPrefix = 'mig_a' where Username = 'mig_a'");

        // --- the filtered unique index: a prefix another row already
        // carries is rejected (the TOCTOU backstop of set-prefix)
        var duplicate = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "insert into PanelUser (Username, Password, [Type], AccountPrefix) values ('mig_c', @password, 1, 'mig_a')",
            new { password }));

        Assert.Contains((await duplicate).Number, new[] { 2601, 2627 });

        // while NULL stays legal for any number of rows — the freeze state
        await connection.ExecuteAsync("""
            insert into PanelUser (Username, Password, [Type]) values
                ('mig_d', @password, 1),
                ('mig_e', @password, 1)
            """,
            new { password });

        // --- the application's friendly-409 source reads the migrated
        // state: taken for another user, free for the row that carries it
        var repo = provider.GetRequiredService<IPanelUserRepository>();

        var mig_a_id = await connection.ExecuteScalarAsync<int>(
            "select Id from PanelUser where Username = 'mig_a'");
        var mig_b_id = await connection.ExecuteScalarAsync<int>(
            "select Id from PanelUser where Username = 'mig_b'");

        Assert.True(await repo.IsPrefixTaken("mig_a", mig_b_id));
        Assert.False(await repo.IsPrefixTaken("mig_a", mig_a_id));
    }
}
