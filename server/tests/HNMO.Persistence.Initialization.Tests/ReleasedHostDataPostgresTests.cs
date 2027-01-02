// <copyright file="ReleasedHostDataPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The data of <see cref="ReleasedHostData"/> goes through the migrations of this version with
/// <see cref="HostDataMigrationCheck"/>, and afterwards the game still reads the same from it, for each season from its own
/// database.
/// <para>
/// A migration to a later version is not covered by this until it's another <see cref="IHostDataMigration"/> here: it has
/// to pass <see cref="CheckAsync"/>.
/// </para>
/// Needs <c>HNMO_TEST_POSTGRES</c> and <c>pg_dump</c>, like <see cref="HostDataUpgradePostgresTests"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ReleasedHostDataPostgresTests
{
    private readonly string _prefix = "hnmo_rel_" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hnmo-released-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _databases = [];
    private HostDataMigrationCheck? _check;
    private CancellationTokenSource _timeout = null!;
    private string _catalog = string.Empty;

    private string Empty => this._prefix + "_empty";

    /// <summary>Creates the database with the initial data, which each season starts from.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var server = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(server))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the data of a released version.");
        }

        var (programs, skipReason) = await HostDataUpgradePostgresTests.FindProgramsAsync(server).ConfigureAwait(false);
        if (programs is null)
        {
            HNMO.Tests.PostgresToolLocator.FailOnCiOrIgnore(skipReason);
            return;
        }

        Directory.CreateDirectory(this._folder);
        this._check = new HostDataMigrationCheck(server, programs, this._folder);
        this._databases.Add(this.Empty);
        var connection = this._check.ConnectionString(this.Empty);
        await PostgresBootstrap.CreateDatabaseAsync(connection, CancellationToken.None).ConfigureAwait(false);
        await HostDataUpgradePostgresTests.MigrateAsync(connection, null, CancellationToken.None).ConfigureAwait(false);
        await PostgresBootstrap.EnsureSharedSchemaAsync(connection).ConfigureAwait(false);

        if (!JsonConverterRegistry.Converters.OfType<HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        }

        using (ConnectionConfigurator.UseTemporarily(new HostDataUpgradePostgresTests.OneDatabaseSettingProvider(connection)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        }

        NpgsqlConnection.ClearAllPools();
        this._catalog = await ReleasedHostData.DescribeCatalogAsync(connection, CancellationToken.None).ConfigureAwait(false);
        Assert.That(this._catalog, Is.Not.EqualTo("14/13+0 x3"), "the catalog has to differ from what was bought");
    }

    /// <summary>Drops the databases and files.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropAsync()
    {
        foreach (var database in this._databases)
        {
            await this._check!.ExecuteAsync($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", CancellationToken.None).ConfigureAwait(false);
        }

        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, recursive: true);
        }
    }

    /// <summary>Starts the time limit.</summary>
    [SetUp]
    public void StartTimeout() => this._timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));

    /// <summary>Ends the time limit.</summary>
    [TearDown]
    public void EndTimeout() => this._timeout?.Dispose();

    /// <summary>The content which the test data has as text is the one which the game writes.</summary>
    [Test]
    public void TheContentIsTheOneOfTheGame()
    {
        var id = ReleasedHostData.Id("s6", 3);
        var purchase = new CashShopStorageItem { Id = id, GiftMessage = "Chúc \"✓\"" };
        CashShopBoughtProduct.Attach(purchase, new CashShopProduct { ItemDefinition = new() { Group = 14, Number = 13 }, Quantity = 3, Price = 77 });
        Assert.That(purchase.GiftMessage, Is.EqualTo(ReleasedHostData.Content(id, "\"Ch\\u00FAc \\u0022\\u2713\\u0022\"")));
    }

    /// <summary>The schema migrations keep it for each season, whose databases have other data under the same names.</summary>
    /// <param name="season">The season key to verify with its own timeout.</param>
    /// <returns>A task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task SchemaMigrationsKeepItForEverySeasonAsync(string season)
    {
        var database = await this.CreateSeasonAsync(season).ConfigureAwait(false);
        await HostDataUpgradePostgresTests.MigrateAsync(this._check!.ConnectionString(database), HostDataUpgradePostgresTests.OldSchema, this._timeout.Token).ConfigureAwait(false);
        Assert.That(await this.CheckAsync(new HostDataUpgradePostgresTests.SchemaMigration(this._check), database, season).ConfigureAwait(false), Is.Empty, season);
        Assert.That(await this.FindSemanticProblemsAsync(database, season).ConfigureAwait(false), Is.Empty, season);
    }

    /// <summary>
    /// After all four seasons are migrated side by side, nothing from one season has crossed into another.
    /// Runs with its own longer timeout so it never crowds the per-season tests.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    [Timeout(480_000)]
    public async Task SchemaMigrationsKeepAllFourSeasonsIsolatedAsync()
    {
        this._timeout.Dispose();
        this._timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));

        var databases = new Dictionary<string, string>();
        foreach (var season in ReleasedHostData.Seasons)
        {
            var database = await this.CreateSeasonAsync(season).ConfigureAwait(false);
            databases.Add(season, database);
            await HostDataUpgradePostgresTests.MigrateAsync(this._check!.ConnectionString(database), HostDataUpgradePostgresTests.OldSchema, this._timeout.Token).ConfigureAwait(false);
            await HostDataUpgradePostgresTests.MigrateAsync(this._check.ConnectionString(database), null, this._timeout.Token).ConfigureAwait(false);
        }

        // Cross-season check only: nothing of a season went into another one after all four were migrated.
        foreach (var (season, database) in databases)
        {
            Assert.That(await this.FindSemanticProblemsAsync(database, season).ConfigureAwait(false), Is.Empty, season);
        }
    }

    /// <summary>The move of the Season 6.3 world brings its own data over, and leaves the database of another season alone.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheMoveOfTheSeasonSixWorldKeepsItAsync()
    {
        var database = await this.CreateSeasonAsync("s6").ConfigureAwait(false);
        var other = await this.CreateSeasonAsync("s9").ConfigureAwait(false);
        var before = await DatabaseParitySnapshot.ReadAsync(this._check!.ConnectionString(other), cancellationToken: this._timeout.Token).ConfigureAwait(false);

        Assert.That(await this.CheckAsync(new HostDataUpgradePostgresTests.SeasonSixMove(this._check), database, "s6").ConfigureAwait(false), Is.Empty);

        var after = await DatabaseParitySnapshot.ReadAsync(this._check.ConnectionString(other), cancellationToken: this._timeout.Token).ConfigureAwait(false);
        Assert.That(before.FindDifferences(after, alsoStructure: true), Is.Empty);
    }

    /// <summary>The first start afterwards and a new catalog change nothing of what waits: neither the message nor what is delivered.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ANewCatalogDoesNotChangeWhatWaitsAsync()
    {
        var database = await this.CreateSeasonAsync("s6").ConfigureAwait(false);
        var connection = this._check!.ConnectionString(database);
        Assert.That(await ReleasedHostData.StartCashShopAsync(connection, this._timeout.Token).ConfigureAwait(false), Is.EqualTo(3), "the ones without a readable content get the current one");
        await this._check.ExecuteAsync(database, """UPDATE config."CashShopProduct" SET "Quantity" = "Quantity" + 5, "Price" = "Price" + 1, "ItemLevel" = 1""", this._timeout.Token).ConfigureAwait(false);
        Assert.That(await ReleasedHostData.StartCashShopAsync(connection, this._timeout.Token).ConfigureAwait(false), Is.Zero);
        Assert.That(await this.FindSemanticProblemsAsync(database, "s6").ConfigureAwait(false), Is.Empty);
    }

    /// <summary>A fraction in the settings stays the same under every culture: read, saved again and read after a migration.</summary>
    /// <param name="culture">The culture of the program.</param>
    /// <returns>A task.</returns>
    [TestCase("en-AU")]
    [TestCase("vi-VN")]
    [TestCase("de-DE")]
    public async Task AFractionStaysTheSameUnderEveryCultureAsync(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.That(1.5.ToString(CultureInfo.CurrentCulture), Is.EqualTo(culture == "en-AU" ? "1.5" : "1,5"), "the culture is really there");
            var database = await this.CreateSeasonAsync("s6").ConfigureAwait(false);
            var connection = this._check!.ConnectionString(database);
            Assert.That(await ReleasedHostData.SaveSettingsAgainAsync(connection, this._timeout.Token).ConfigureAwait(false), Does.Contain("\"MuunEvoPointMultiplier\": 1.5"));
            await HostDataUpgradePostgresTests.MigrateAsync(connection, HostDataUpgradePostgresTests.OldSchema, this._timeout.Token).ConfigureAwait(false);
            await HostDataUpgradePostgresTests.MigrateAsync(connection, null, this._timeout.Token).ConfigureAwait(false);
            Assert.That(await this.FindSemanticProblemsAsync(database, "s6").ConfigureAwait(false), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// After the migrations, a player changes in the game through all pages of the vault, also twice and to the ones which
    /// weren't confirmed: each shows what it had, once, and nothing is lost when they are saved.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ThePlayerFindsEverythingInEveryVaultPageAsync()
    {
        var database = await this.CreateSeasonAsync("s6").ConfigureAwait(false);
        var connection = this._check!.ConnectionString(database);
        await HostDataUpgradePostgresTests.MigrateAsync(connection, HostDataUpgradePostgresTests.OldSchema, this._timeout.Token).ConfigureAwait(false);
        await HostDataUpgradePostgresTests.MigrateAsync(connection, null, this._timeout.Token).ConfigureAwait(false);
        using var game = new RealmProcess(
            "s6",
            database,
            new Dictionary<string, string> { ["HNMO_PROBE_DATABASE"] = connection, ["HNMO_SHARED_DB_NAME"] = database, ["HNMO_SEASON"] = "s6", ["HNMO_DEVELOPER_HUB"] = "off" },
            this._folder);
        await game.WaitForStartAsync(this._timeout.Token).ConfigureAwait(false);
        await game.AskAsync("load test2", this._timeout.Token).ConfigureAwait(false);
        var expected = ReleasedHostData.ExpectedPages("s6");
        foreach (var page in new[] { 0, 1, 2, 3, 4, 3, 2, 1, 0, 4, 1 })
        {
            var answer = await game.AskAsync($"vault test2 {page}", this._timeout.Token).ConfigureAwait(false);
            Assert.That(answer.GetProperty("success").GetBoolean(), Is.True, answer.ToString());
            Assert.That(answer.GetProperty("content").GetString(), Is.EqualTo(expected[page]), $"page {page}");
        }

        // The restored page has a storage now; the others are the same.
        var actual = (await ReleasedHostData.DescribeAsync(connection, this._timeout.Token).ConfigureAwait(false)).Where(line => line.Contains("vault", StringComparison.Ordinal)).ToList();
        var same = ReleasedHostData.Expected("s6", this._catalog).Where(line => line.StartsWith("vault test2 page", StringComparison.Ordinal) && !line.Contains("page 3", StringComparison.Ordinal));
        Assert.That(actual, Has.Count.EqualTo(6).And.SupersetOf(same));
        Assert.That(actual, Has.Some.EqualTo("vault test2: page 1 open and noted as open, 3 bought, not confirmed: "));
        Assert.That(actual, Has.Some.Matches("^vault test2 page 3 [-0-9a-f]+: 3001 Zen, [-0-9a-f]+ 14/16\\+1 in slot 5$"));
    }

    /// <summary>The negative controls: a migration which does one of these things to the data is refused, by the comparison of the rows and by what the game reads.</summary>
    /// <param name="fault">What the migration does with the data of the target.</param>
    /// <param name="row">The start of the problem of the rows.</param>
    /// <param name="meaning">A part of the problem of what the game reads.</param>
    /// <returns>A task.</returns>
    [TestCase("""UPDATE data."CashShopStorageItem" SET "GiftMessage" = NULL WHERE "GiftMessage" LIKE '%bought-product%'""", "run, target: data.CashShopStorageItem: ", "missing: purchase 01000000-0000-4000-8000-000000000001: ")]
    [TestCase("""UPDATE data."CashShopStorageItem" SET "GiftMessage" = "GiftMessage"::jsonb ->> 'Message' WHERE "GiftMessage" LIKE '%"Message":"Ch%'""", "run, target: data.CashShopStorageItem: ", "missing: purchase 01000000-0000-4000-8000-000000000002: ")]
    [TestCase("""UPDATE data."CashShopStorageItem" SET "Id" = gen_random_uuid() WHERE "Id" = '01000000-0000-4000-8000-000000000002'""", "run, target: data.CashShopStorageItem: ", "missing: purchase 01000000-0000-4000-8000-000000000002: ")]
    [TestCase("""UPDATE config."PlugInConfiguration" SET "CustomConfiguration" = replace("CustomConfiguration", '"MuunEvoPointMultiplier": 1.5', '"MuunEvoPointMultiplier": 1')""", "run, target: config.PlugInConfiguration: ", "missing: multiplier 1.5")]
    [TestCase("""DELETE FROM hnmo.player_feature_state WHERE feature = 'accountSafety.account' AND scope_id = 'test1'""", "run, target: hnmo.player_feature_state: ", "missing: account test1: ")]
    [TestCase("""DELETE FROM hnmo.player_feature_state WHERE feature = 'playerStore.pendingLock' AND scope_id LIKE 'slot:%'""", "run, target: hnmo.player_feature_state: ", "missing: lock slot:")]
    [TestCase("""DELETE FROM data."ItemStorage" WHERE "Id" NOT IN (SELECT "VaultId" FROM data."Account" WHERE "VaultId" IS NOT NULL UNION SELECT "InventoryId" FROM data."Character" WHERE "InventoryId" IS NOT NULL UNION SELECT "MerchantStoreId" FROM config."MonsterDefinition" WHERE "MerchantStoreId" IS NOT NULL)""", "run, target: data.ItemStorage: ", "unexpected: vault test2 page 2 01000000-0000-4000-8000-000000000032: never saved")]
    [TestCase("""UPDATE hnmo.player_feature_state SET payload_json = jsonb_set(jsonb_set(payload_json::jsonb, '{storageIds,0}', payload_json::jsonb #> '{storageIds,2}'), '{storageIds,2}', payload_json::jsonb #> '{storageIds,0}') WHERE feature = 'multiVault.account'""", "run, target: hnmo.player_feature_state: ", "missing: vault test2 page 0 ")]
    [TestCase("""UPDATE hnmo.player_feature_state SET payload_json = jsonb_set(payload_json::jsonb, '{unconfirmedPages}', '[]') WHERE feature = 'multiVault.account'""", "run, target: hnmo.player_feature_state: ", "not confirmed: 3 4")]
    [TestCase("""UPDATE data."Account" SET "VaultId" = '01000000-0000-4000-8000-000000000030' WHERE "LoginName" = 'test2'""", "run, target: data.Account: ", "unexpected: vault test2: page 0 open and not noted as open")]
    [TestCase("""UPDATE data."Item" SET "ItemStorageId" = '01000000-0000-4000-8000-000000000030', "ItemSlot" = 9 WHERE "Id" = '01000000-0000-4000-8000-000000000044'""", "run, target: data.Item: ", "missing: vault test2 page 2 ")]
    [TestCase("""INSERT INTO data."Item" SELECT (json_populate_record(i, json_build_object('Id', gen_random_uuid(), 'ItemStorageId', '01000000-0000-4000-8000-000000000032', 'ItemSlot', 20))).* FROM data."Item" i WHERE "Id" = '01000000-0000-4000-8000-000000000042'""", "run, target: data.Item: ", "missing: vault test2 page 2 ")]
    [TestCase("""DELETE FROM hnmo.player_feature_state WHERE feature = 'multiVault.storage'""", "run, target: hnmo.player_feature_state: ", "missing: older vault page test2:3: ")]
    [TestCase("mix", "run, target: hnmo.player_feature_state: ", "unexpected: account test1: item 02000000-0000-4000-8000-000000000011")]
    public async Task ALossIsRefusedAsync(string fault, string row, string meaning)
    {
        var database = await this.CreateSeasonAsync("s6").ConfigureAwait(false);
        if (fault == "mix")
        {
            // The same account was locked in another season; its row wins.
            var rows = ReleasedHostData.Sql("s9");
            fault = rows[rows.IndexOf("INSERT INTO hnmo.player_feature_state", StringComparison.Ordinal)..].TrimEnd().TrimEnd(';')
                + " ON CONFLICT (feature, scope_id) DO UPDATE SET payload_json = excluded.payload_json";
        }

        var problems = await this.CheckAsync(new FaultyCopy(this._check!, fault), database, "s6").ConfigureAwait(false);
        Assert.That(problems, Has.Some.StartsWith(row));
        Assert.That(problems, Has.Some.Contains(meaning));
    }

    /// <summary>
    /// Everything which a migration of the data of a season has to pass: the comparison of all rows, with broken off and
    /// repeated runs, and what the game reads from the source and the target, after one and after two runs.
    /// </summary>
    private async Task<IReadOnlyList<string>> CheckAsync(IHostDataMigration migration, string database, string season)
    {
        // A copy, because the comparison drops its target, and a migration may note in the source that it's done.
        var check = this._check!;
        var source = database + "_source";
        var target = migration.IsInPlace ? source : database + "_target";
        this._databases.AddRange(new[] { source, target }.Distinct());
        await check.ExecuteAsync($"CREATE DATABASE \"{source}\" TEMPLATE \"{database}\"", this._timeout.Token).ConfigureAwait(false);

        var problems = (await check.FindProblemsAsync(migration, database, this._timeout.Token).ConfigureAwait(false)).ToList();
        for (var run = 1; run <= 2; run++)
        {
            await migration.RunAsync(check.ConnectionString(source), check.ConnectionString(target), null, this._timeout.Token).ConfigureAwait(false);
            foreach (var place in new[] { source, target }.Distinct())
            {
                problems.AddRange((await this.FindSemanticProblemsAsync(place, season).ConfigureAwait(false)).Select(problem => $"{(place == target ? "target" : "source")} after run {run}: {problem}"));
            }
        }

        return problems;
    }

    private async Task<IReadOnlyList<string>> FindSemanticProblemsAsync(string database, string season)
    {
        var expected = ReleasedHostData.Expected(season, this._catalog);
        var actual = await ReleasedHostData.DescribeAsync(this._check!.ConnectionString(database), this._timeout.Token).ConfigureAwait(false);
        return [.. expected.Except(actual).Select(line => "missing: " + line), .. actual.Except(expected).Select(line => "unexpected: " + line)];
    }

    private async Task<string> CreateSeasonAsync(string season)
    {
        var name = $"{this._prefix}_{this._databases.Count}";
        this._databases.Add(name);
        await this._check!.ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{this.Empty}\"", this._timeout.Token).ConfigureAwait(false);
        await this._check.ExecuteAsync(name, ReleasedHostData.Sql(season), this._timeout.Token).ConfigureAwait(false);
        return name;
    }

    /// <summary>A stand-in for the negative controls: copies the database once and spoils something. It isn't a migration of the game.</summary>
    private sealed class FaultyCopy(HostDataMigrationCheck check, string fault) : IHostDataMigration
    {
        public bool IsInPlace => false;

        public IReadOnlyList<string> BreakPoints => [];

        public DatabaseParityScope Source => DatabaseParityScope.Everything;

        public DatabaseParityScope Moved => DatabaseParityScope.Everything;

        public async Task RunAsync(string source, string target, string? breakAt, CancellationToken cancellationToken)
        {
            if (await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(target).ConfigureAwait(false))
            {
                return;
            }

            var name = new NpgsqlConnectionStringBuilder(target).Database!;
            await check.ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{new NpgsqlConnectionStringBuilder(source).Database}\"", cancellationToken).ConfigureAwait(false);
            await check.ExecuteAsync(name, fault, cancellationToken).ConfigureAwait(false);
        }
    }
}
