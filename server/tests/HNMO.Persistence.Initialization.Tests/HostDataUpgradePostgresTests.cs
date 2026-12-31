// <copyright file="HostDataUpgradePostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Threading;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Updating a host keeps its data: the migrations of this version run through <see cref="HostDataMigrationCheck"/> on a
/// filled database (the Season 6 data with its test accounts, characters and items, plus coins, coin grants, jewel bank,
/// operations, letters, a guild, auctions, item traces, chat and feature state).
/// <para>
/// This covers the migrations which exist: the schema migrations and the move of the Season 6.3 world. A migrator to a
/// later version isn't covered until it's plugged in as another <see cref="IHostDataMigration"/>.
/// </para>
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a superuser;
/// <c>pg_dump</c> and <c>pg_restore</c> come from <c>HNMO_TEST_POSTGRES_BIN</c> or the system. The databases have unique
/// names and are dropped afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class HostDataUpgradePostgresTests
{
    /// <summary>The last schema migration of the "old" version; four more follow.</summary>
    internal const string OldSchema = "20261212024336_AddCharacterTimedEffects";

    private const string ChangesSource = "changes the source";
    private const string LosesRow = "loses a row";
    private const string PaysAgain = "pays again on a second run";
    private const string LeavesRest = "leaves something of a broken run";
    private const string DoesNotStop = "does not stop";

    /// <summary>What players leave behind and the initial data doesn't have.</summary>
    private const string PlayedSql = """
        UPDATE data."Account" SET "WCoinC" = 100 + right("LoginName", 1)::int, "WCoinP" = 10, "GoblinPoints" = 7 WHERE "LoginName" ~ '^test[0-9]$';
        INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "AppliedAt", "CoinType", "CreatedAt", "Reason", "Reference")
            SELECT gen_random_uuid(), a."Id", 10 + n, CASE WHEN n % 2 = 0 THEN now() END, n % 3, now(), 'daily', CASE WHEN n < 4 THEN 'vipdaily:' ELSE 'manual:' END || "LoginName" || ':' || n
            FROM data."Account" a, generate_series(1, 6) n WHERE "LoginName" ~ '^test[0-9]$';
        INSERT INTO data."JewelBankBalance" ("Id", "AccountId", "JewelKey", "Count")
            SELECT gen_random_uuid(), "Id", k, length(k) * 3 FROM data."Account", unnest(ARRAY['bless', 'soul', 'chaos']) k WHERE "LoginName" ~ '^test[0-9]$';
        INSERT INTO data."AssetOperation" ("Id", "AccountId", "Kind", "PayloadHash", "Detail", "PendingCount", "Source", "CreatedAt")
            SELECT gen_random_uuid(), "Id", 'jewel-bank', md5("LoginName"), '{"text": "Kết quả ✓"}', 0, 'game', now() FROM data."Account" WHERE "LoginName" ~ '^test[0-9]$';
        INSERT INTO data."LetterHeader" ("Id", "LetterDate", "ReadFlag", "ReceiverId", "SenderName", "Subject")
            SELECT gen_random_uuid(), now(), false, "Id", 'Sender', CASE WHEN row_number() OVER (ORDER BY "Id") % 2 = 0 THEN 'Chào bạn' ELSE '' END FROM data."Character" LIMIT 20;
        INSERT INTO data."LetterBody" ("Id", "Animation", "HeaderId", "Message", "Rotation")
            SELECT gen_random_uuid(), 1, "Id", E'line 1\nline 2, "quoted"', 2 FROM data."LetterHeader";
        INSERT INTO guild."Guild" ("Id", "Name", "Score", "Notice", "Logo") VALUES ('00000000-0000-0000-0000-0000000000a1', 'Parity', 12, 'hi', '\x00ff10');
        INSERT INTO guild."GuildMember" ("Id", "GuildId", "Status") SELECT "Id", '00000000-0000-0000-0000-0000000000a1', 0 FROM data."Character" LIMIT 5;
        INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc) SELECT 'activityLog.entry', 'entry' || n, jsonb_build_object('kind', 'trade', 'n', n), now() FROM generate_series(1, 50) n;
        INSERT INTO hnmo.archived_feature_state (feature, scope_id, payload_json, updated_at_utc, archived_at_utc) VALUES ('activityLog.entry', 'old', '{}', now(), now());
        INSERT INTO hnmo.shared_plugin_setting (type_id, is_active, updated_utc) VALUES (gen_random_uuid(), true, now());
        INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, text) SELECT now(), 0, 'Lorencia', 'Sender', "Id", 0, 'xin chào' FROM data."Account" LIMIT 10;
        INSERT INTO hnmo.item_origin (serial, source_kind, created_at_utc, item_group, item_number, item_level) SELECT gen_random_uuid(), 'drop', now(), 1, n, 2 FROM generate_series(1, 30) n;
        INSERT INTO hnmo.item_trace_event (id, serial, event_kind, occurred_at_utc) SELECT gen_random_uuid(), serial, 'trade', now() FROM hnmo.item_origin;
        INSERT INTO hnmo.item_auctions (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, created_at_utc, ends_at_utc, status)
            VALUES ('auction1', 'test1', 'Seller', '{"serial": "11111111-1111-1111-1111-111111111111"}', 0, 100, 120, 1, now(), now() + interval '1 day', 0);
        INSERT INTO hnmo.item_auction_bids (id, auction_id, bidder_login, bidder_character, amount, placed_at_utc) VALUES ('bid1', 'auction1', 'test2', 'Bidder', 120, now());
        INSERT INTO hnmo.item_auction_payouts (id, auction_id, recipient_login, currency, amount, reason, created_at_utc) VALUES ('payout1', 'auction0', 'test3', 0, 55, 'sold', now());
        """;

    /// <summary>What the move of the Season 6.3 world notes in the source.</summary>
    private static readonly string[] SplitNotes = ["hnmo.hnmo_split_migration", "hnmo.hnmo_split_migration_check"];

    private readonly string _prefix = "hnmo_up_" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "hnmo-upgrade-" + Guid.NewGuid().ToString("N"));
    private HostDataMigrationCheck? _check;
    private CancellationTokenSource _timeout = null!;
    private int _copies;

    private string Filled => this._prefix + "_filled";

    /// <summary>Creates the filled database.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task FillDatabaseAsync()
    {
        var server = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(server))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the upgrade of host data.");
        }

        var (programs, skipReason) = await FindProgramsAsync(server).ConfigureAwait(false);
        if (programs is null)
        {
            Assert.Ignore(skipReason);
            return;
        }

        Directory.CreateDirectory(this._folder);
        this._check = new HostDataMigrationCheck(server, programs, this._folder);
        var connection = this._check.ConnectionString(this.Filled);
        await PostgresBootstrap.CreateDatabaseAsync(connection, CancellationToken.None).ConfigureAwait(false);
        await MigrateAsync(connection, null, CancellationToken.None).ConfigureAwait(false);
        await PostgresBootstrap.EnsureSharedSchemaAsync(connection).ConfigureAwait(false);

        if (!JsonConverterRegistry.Converters.OfType<HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        }

        using (ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(connection)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        }

        await this._check.ExecuteAsync(this.Filled, PlayedSql, CancellationToken.None).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();

        var filled = await DatabaseParitySnapshot.ReadAsync(connection).ConfigureAwait(false);
        foreach (var table in new[] { "data.Account", "data.Character", "data.Item", "data.CashShopCoinGrant", "data.JewelBankBalance", "data.AssetOperation", "data.LetterHeader", "data.LetterBody", "guild.Guild", "guild.GuildMember", "hnmo.item_auctions", "hnmo.item_origin", "hnmo.item_trace_event", "hnmo.chat_log", "hnmo.player_feature_state", "config.ItemDefinition" })
        {
            Assert.That(filled.Tables[table].Rows, Is.Positive, table);
        }

        await TestContext.Progress.WriteLineAsync($"MEASURED filled database: {filled.Tables.Count} tables, {filled.Rows} rows, {filled.Tables["data.Account"].Rows} accounts, {filled.Tables["data.Character"].Rows} characters, {filled.Tables["data.Item"].Rows} items").ConfigureAwait(false);
    }

    /// <summary>Drops the databases and files.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropAsync()
    {
        if (this._check is null)
        {
            return;
        }

        for (var i = 0; i < this._copies; i++)
        {
            await this._check.ExecuteAsync($"DROP DATABASE IF EXISTS \"{this._prefix}_{i}\" WITH (FORCE)", CancellationToken.None).ConfigureAwait(false);
        }

        await this._check.ExecuteAsync($"DROP DATABASE IF EXISTS \"{this.Filled}\" WITH (FORCE)", CancellationToken.None).ConfigureAwait(false);
        Directory.Delete(this._folder, recursive: true);
    }

    /// <summary>Starts the time limit.</summary>
    [SetUp]
    public void StartTimeout() => this._timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));

    /// <summary>Ends the time limit.</summary>
    [TearDown]
    public void EndTimeout() => this._timeout?.Dispose();

    /// <summary>The schema migrations keep all data of an older database, also after one was stopped in between or in the middle.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SchemaMigrationsKeepAllDataAsync()
    {
        var database = await this.CopyFilledAsync().ConfigureAwait(false);
        await MigrateAsync(this._check!.ConnectionString(database), OldSchema, this._timeout.Token).ConfigureAwait(false);
        var problems = await this._check.FindProblemsAsync(new SchemaMigration(this._check), database, this._timeout.Token).ConfigureAwait(false);
        Assert.That(problems, Is.Empty);
    }

    /// <summary>The move of the Season 6.3 world keeps the source and brings all rows of the world over, also after broken runs.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheMoveOfTheSeasonSixWorldKeepsAllDataAsync()
    {
        var database = await this.CopyFilledAsync().ConfigureAwait(false);
        var migration = new SeasonSixMove(this._check!);

        // What isn't moved is listed here, so that a table which the move forgets is noticed.
        var all = await DatabaseParitySnapshot.ReadAsync(this._check!.ConnectionString(database), cancellationToken: this._timeout.Token).ConfigureAwait(false);
        Assert.That(
            all.Tables.Where(table => table.Value.Rows > 0 && !migration.Moved.IncludesTable!(table.Key)).Select(table => table.Key),
            Is.SubsetOf(new[] { "hnmo.shared_plugin_setting", "hnmo.one_time_job", "public.__EFMigrationsHistory" }));

        var problems = await this._check.FindProblemsAsync(migration, database, this._timeout.Token).ConfigureAwait(false);
        Assert.That(problems, Is.Empty);
    }

    /// <summary>A backup brings everything back; a cut, a changed and an outdated one are noticed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ABackupIsOnlyGoodIfItBringsEverythingBackAsync()
    {
        var token = this._timeout.Token;
        var database = await this.CopyFilledAsync().ConfigureAwait(false);
        var before = await DatabaseParitySnapshot.ReadAsync(this._check!.ConnectionString(database), cancellationToken: token).ConfigureAwait(false);
        var (file, checksum) = await this._check.BackUpAsync(database, token).ConfigureAwait(false);
        Assert.That(await this._check.CheckBackupAsync(file, checksum, before, token).ConfigureAwait(false), Is.Empty);

        var content = await File.ReadAllBytesAsync(file, token).ConfigureAwait(false);
        var cut = file + ".cut";
        await File.WriteAllBytesAsync(cut, content[..(content.Length / 2)], token).ConfigureAwait(false);
        Assert.That(await this._check.CheckBackupAsync(cut, checksum, before, token).ConfigureAwait(false), Is.EqualTo(new[] { "the file isn't the one which was written" }));
        Assert.That(await this._check.CheckBackupAsync(cut, null, before, token).ConfigureAwait(false), Has.Count.EqualTo(1).And.Some.StartsWith("pg_restore failed"));

        // One coin changed after the backup.
        await this._check.ExecuteAsync(database, """UPDATE data."Account" SET "WCoinC" = "WCoinC" + 1 WHERE "LoginName" = 'test1'""", token).ConfigureAwait(false);
        var after = await DatabaseParitySnapshot.ReadAsync(this._check.ConnectionString(database), cancellationToken: token).ConfigureAwait(false);
        Assert.That(await this._check.CheckBackupAsync(file, checksum, after, token).ConfigureAwait(false), Has.Count.EqualTo(1).And.Some.StartsWith("data.Account: sums differ: WCoinC "));
    }

    /// <summary>The negative controls of the comparison: each kind of loss is found and named.</summary>
    /// <param name="sql">What happens to the data.</param>
    /// <param name="expected">The start of the only difference.</param>
    /// <returns>A task.</returns>
    [TestCase("""DELETE FROM data."LetterBody" WHERE "Id" = (SELECT min("Id"::text)::uuid FROM data."LetterBody")""", "data.LetterBody: ")]
    [TestCase("""UPDATE data."Account" SET "GoblinPoints" = "GoblinPoints" - 1 WHERE "LoginName" = 'test2'""", "data.Account: sums differ: GoblinPoints ")]
    [TestCase("""UPDATE data."Account" SET "WCoinC" = CASE "LoginName" WHEN 'test1' THEN 102 ELSE 101 END WHERE "LoginName" IN ('test1', 'test2')""", "data.Account: same sums, other values")]
    [TestCase("""UPDATE data."Character" SET "Name" = lower("Name") WHERE "Id" = (SELECT "Id" FROM data."Character" WHERE "Name" <> lower("Name") LIMIT 1)""", "data.Character: same sums, other values")]
    [TestCase("""UPDATE data."LetterHeader" SET "Subject" = NULL WHERE "Subject" = ''""", "data.LetterHeader: same sums, other values")]
    [TestCase("""DROP TABLE hnmo.chat_log""", "hnmo.chat_log: the table is missing")]
    [TestCase("""ALTER TABLE data."Account" DROP COLUMN "WCoinP" """, "data.Account: columns missing [WCoinP integer]")]
    public async Task EveryLossIsFoundAsync(string sql, string expected)
    {
        var database = await this.CopyFilledAsync().ConfigureAwait(false);
        var connection = this._check!.ConnectionString(database);
        var before = await DatabaseParitySnapshot.ReadAsync(connection, cancellationToken: this._timeout.Token).ConfigureAwait(false);
        await this._check.ExecuteAsync(database, sql, this._timeout.Token).ConfigureAwait(false);
        var after = await DatabaseParitySnapshot.ReadAsync(connection, cancellationToken: this._timeout.Token).ConfigureAwait(false);
        Assert.That(before.FindDifferences(after, alsoStructure: false), Has.Count.EqualTo(1).And.Some.StartsWith(expected));
    }

    /// <summary>The negative controls of the whole check: a migration which isn't safe is refused, whatever is wrong with it.</summary>
    /// <param name="faults">What the migration does wrong.</param>
    /// <param name="expected">The start of each problem which has to be found.</param>
    /// <returns>A task.</returns>
    [TestCase(new string[0], new string[0])]
    [TestCase(
        new[] { ChangesSource, LosesRow, PaysAgain },
        new[] { "broken off 'middle', source: data.Account: sums differ: WCoinC ", "run, target: data.Item: ", "second run, target: data.JewelBankBalance: sums differ: Count " })]
    [TestCase(
        new[] { LeavesRest, DoesNotStop },
        new[] { "run, compared with an undisturbed one: public.leftover: the table is new", "broken off 'middle': the run didn't break off" })]
    public async Task AnUnsafeMigrationIsRefusedAsync(string[] faults, string[] expected)
    {
        var database = await this.CopyFilledAsync().ConfigureAwait(false);
        var problems = await this._check!.FindProblemsAsync(new CopyMigration(this._check, faults), database, this._timeout.Token).ConfigureAwait(false);
        Assert.That(problems.Count == 0, Is.EqualTo(expected.Length == 0), string.Join(Environment.NewLine, problems));
        foreach (var problem in expected)
        {
            Assert.That(problems, Has.Some.StartsWith(problem));
        }
    }

    /// <summary>Finds the programs for the backups matching the PostgreSQL server major version.</summary>
    /// <param name="serverConnectionString">Optional PostgreSQL connection string to query <c>server_version_num</c>.</param>
    /// <returns>The folder with matching <c>pg_dump</c> and <c>pg_restore</c>, or <see langword="null"/> and a skip reason.</returns>
    internal static async Task<(string? Folder, string SkipReason)> FindProgramsAsync(string? serverConnectionString = null)
    {
        var serverMajor = await TryGetServerMajorVersionAsync(serverConnectionString).ConfigureAwait(false);
        var folders = new List<string>();
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN") is { Length: > 0 } configured)
        {
            folders.Add(configured);
        }

        if (Directory.Exists("/usr/lib/postgresql"))
        {
            var dirs = Directory.GetDirectories("/usr/lib/postgresql")
                .OrderByDescending(d => int.TryParse(Path.GetFileName(d), out var v) ? v : 0)
                .Select(d => Path.Combine(d, "bin"))
                .ToList();
            if (serverMajor is { } major)
            {
                var exact = dirs.FirstOrDefault(d => string.Equals(Path.GetFileName(Path.GetDirectoryName(d)), major.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
                if (exact is not null)
                {
                    folders.Add(exact);
                }
            }

            folders.AddRange(dirs);
        }

        int? newerFound = null;
        foreach (var folder in folders.Distinct(StringComparer.Ordinal))
        {
            if (!Directory.Exists(folder)
                || !Directory.EnumerateFiles(folder, "pg_restore*").Any()
                || !Directory.EnumerateFiles(folder, "pg_dump*").Any())
            {
                continue;
            }

            if (serverMajor is { } major && await TryGetToolMajorVersionAsync(folder).ConfigureAwait(false) is { } toolMajor)
            {
                if (toolMajor > major)
                {
                    newerFound ??= toolMajor;
                    continue;
                }
            }

            return (folder, string.Empty);
        }

        return newerFound is { } newer && serverMajor is { } srv
            ? (null, $"pg_dump/pg_restore major version ({newer}) is newer than PostgreSQL {srv} server; set HNMO_TEST_POSTGRES_BIN to matching tools.")
            : (null, "pg_dump and pg_restore are missing; set HNMO_TEST_POSTGRES_BIN to their folder.");
    }

    /// <summary>Finds the programs for the backups.</summary>
    /// <returns>The folder with <c>pg_dump</c> and <c>pg_restore</c>; <see langword="null"/> if they are missing.</returns>
    internal static string? FindPrograms()
        => FindProgramsAsync().GetAwaiter().GetResult().Folder;

    private static async Task<int?> TryGetServerMajorVersionAsync(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            await using var conn = new Npgsql.NpgsqlConnection(connectionString);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT current_setting('server_version_num')::int / 10000;";
            var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return result is null ? null : Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<int?> TryGetToolMajorVersionAsync(string folder)
    {
        try
        {
            var exe = Directory.EnumerateFiles(folder, "pg_dump*").FirstOrDefault();
            if (exe is null)
            {
                return null;
            }

            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (proc is null)
            {
                return null;
            }

            var output = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await proc.WaitForExitAsync().ConfigureAwait(false);
            var match = System.Text.RegularExpressions.Regex.Match(output, @"\b(\d+)(?:\.\d+)?\s*$");
            return match.Success && int.TryParse(match.Groups[1].Value, out var major) ? major : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Runs the schema migrations.</summary>
    /// <param name="connection">The connection string of the database.</param>
    /// <param name="migration">The last one to run, also backwards; <see langword="null"/> for all.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    internal static async Task MigrateAsync(string connection, string? migration, CancellationToken cancellationToken)
    {
        await using var context = new EntityDataContext { ConnectionStringOverride = connection };
        await context.GetService<IMigrator>().MigrateAsync(migration, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> CopyFilledAsync()
    {
        var name = $"{this._prefix}_{this._copies++}";
        await this._check!.ExecuteAsync($"CREATE DATABASE \"{name}\" TEMPLATE \"{this.Filled}\"", this._timeout.Token).ConfigureAwait(false);
        return name;
    }

    /// <summary>The schema migrations which the server runs at its start, in the database of the host itself.</summary>
    internal sealed class SchemaMigration(HostDataMigrationCheck check) : IHostDataMigration
    {
        private const string Between = "between two migrations";
        private const string Within = "within a migration";

        public bool IsInPlace => true;

        public IReadOnlyList<string> BreakPoints { get; } = [Between, Within];

        /// <summary>Gets all but the list of the applied migrations; new columns don't count, see <see cref="HostDataMigrationCheck"/>.</summary>
        public DatabaseParityScope Source { get; } = new(table => table != "public.__EFMigrationsHistory");

        public DatabaseParityScope Moved => this.Source;

        public async Task RunAsync(string source, string target, string? breakAt, CancellationToken cancellationToken)
        {
            if (breakAt == Between)
            {
                await MigrateAsync(source, "20261225041500_AddFinishedQuestNumbers", cancellationToken).ConfigureAwait(false);
                throw new IOException("the program stopped");
            }

            if (breakAt == Within)
            {
                await this.BreakWithinAsync(source, cancellationToken).ConfigureAwait(false);
                return;
            }

            await MigrateAsync(source, null, cancellationToken).ConfigureAwait(false);
            await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(source, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Lets the last migration wait in its middle, for a table which somebody reads, and cuts its connection there.</summary>
        private async Task BreakWithinAsync(string source, CancellationToken cancellationToken)
        {
            await using var reader = new NpgsqlConnection(source);
            await reader.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await reader.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand("""LOCK TABLE config."DropItemGroup" IN ACCESS SHARE MODE""", reader, transaction);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            var migration = MigrateAsync(source, null, cancellationToken);
            await using var observer = new NpgsqlConnection(check.ConnectionString("postgres"));
            await observer.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cut = new NpgsqlCommand("SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = @database AND wait_event_type = 'Lock' AND query LIKE 'ALTER TABLE config.%'", observer);
            cut.Parameters.AddWithValue("database", reader.Database);
            while (Convert.ToInt32(await cut.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 0)
            {
                Assert.That(migration.IsCompleted, Is.False, "the migration waits for the table");
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            }

            await migration.ConfigureAwait(false);
        }
    }

    /// <summary>The move of the Season 6.3 world into a database of its own, as the update runs it.</summary>
    internal sealed class SeasonSixMove(HostDataMigrationCheck check) : IHostDataMigration
    {
        private const string WhileCopying = "while copying";
        private const string WhileComparing = "while comparing";
        private const string ConnectionsLost = "connections lost while copying";

        public bool IsInPlace => false;

        public IReadOnlyList<string> BreakPoints { get; } = [WhileCopying, WhileComparing, ConnectionsLost];

        public DatabaseParityScope Source { get; } = new(table => !SplitNotes.Contains(table));

        /// <summary>Gets the tables which the move is meant to copy. Open daily coins are paid by the source, so they arrive as paid.</summary>
        public DatabaseParityScope Moved { get; } = new(
            table => SplitSeasonSixMigrator.ShouldCopyTable(table.Split('.')[0], table.Split('.')[1]),
            table => SplitSeasonSixMigrator.BuildCopyFilterSql(table.Split('.')[0], table.Split('.')[1]),
            ["data.CashShopCoinGrant.AppliedAt"]);

        public async Task RunAsync(string source, string target, string? breakAt, CancellationToken cancellationToken)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var progress = new Observer(step =>
            {
                var isMiddle = step.Step == SplitMigrationStep.Copying && step.TablesDone == step.TablesTotal / 2;
                if ((breakAt == WhileCopying && isMiddle) || (breakAt == WhileComparing && step.Step == SplitMigrationStep.Comparing))
                {
                    stop.Cancel();
                }
                else if (breakAt == ConnectionsLost && isMiddle)
                {
                    using var connection = new NpgsqlConnection(check.ConnectionString("postgres"));
                    connection.Open();
                    using var cut = new NpgsqlCommand("SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname IN (@source, @target)", connection);
                    cut.Parameters.AddWithValue("source", new NpgsqlConnectionStringBuilder(source).Database!);
                    cut.Parameters.AddWithValue("target", new NpgsqlConnectionStringBuilder(target).Database!);
                    cut.ExecuteNonQuery();
                }
            });

            await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(source, target, SplitEnabled: true, IsSeasonSixRealm: true, CopyChatLog: true, StartOver: true, Progress: progress),
                stop.Token).ConfigureAwait(false);
        }

        private sealed class Observer(Action<SplitMigrationProgress> action) : IProgress<SplitMigrationProgress>
        {
            public void Report(SplitMigrationProgress value) => action(value);
        }
    }

    /// <summary>A stand-in for the negative controls: copies the database, with faults. It isn't a migration of the game.</summary>
    private sealed class CopyMigration(HostDataMigrationCheck check, string[] faults) : IHostDataMigration
    {
        public bool IsInPlace => false;

        public IReadOnlyList<string> BreakPoints { get; } = ["middle"];

        public DatabaseParityScope Source => DatabaseParityScope.Everything;

        public DatabaseParityScope Moved => DatabaseParityScope.Everything;

        public async Task RunAsync(string source, string target, string? breakAt, CancellationToken cancellationToken)
        {
            var sourceName = new NpgsqlConnectionStringBuilder(source).Database!;
            var targetName = new NpgsqlConnectionStringBuilder(target).Database!;
            if (await SplitSeasonSixMigratorPostgresTests.DatabaseExistsAsync(target).ConfigureAwait(false))
            {
                await IfAsync(PaysAgain, targetName, """UPDATE data."JewelBankBalance" SET "Count" = "Count" + 1""").ConfigureAwait(false);
                return;
            }

            if (breakAt is not null)
            {
                await IfAsync(ChangesSource, sourceName, """UPDATE data."Account" SET "WCoinC" = "WCoinC" + 1 WHERE "LoginName" = 'test1'""").ConfigureAwait(false);
                await IfAsync(LeavesRest, "postgres", $"CREATE DATABASE \"{targetName}\" TEMPLATE \"{sourceName}\"").ConfigureAwait(false);
                await IfAsync(LeavesRest, targetName, "CREATE TABLE public.leftover (id int)").ConfigureAwait(false);
                if (faults.Contains(DoesNotStop))
                {
                    return;
                }

                throw new IOException("the program stopped");
            }

            await check.ExecuteAsync($"CREATE DATABASE \"{targetName}\" TEMPLATE \"{sourceName}\"", cancellationToken).ConfigureAwait(false);
            await IfAsync(LosesRow, targetName, """DELETE FROM data."Item" WHERE "Id" = (SELECT i."Id" FROM data."Item" i WHERE NOT EXISTS (SELECT 1 FROM data."ItemOptionLink" o WHERE o."ItemId" = i."Id") LIMIT 1)""").ConfigureAwait(false);

            Task IfAsync(string fault, string database, string sql) => faults.Contains(fault) ? check.ExecuteAsync(database, sql, cancellationToken) : Task.CompletedTask;
        }
    }

    /// <summary>Lets every context connect to one database.</summary>
    internal sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
