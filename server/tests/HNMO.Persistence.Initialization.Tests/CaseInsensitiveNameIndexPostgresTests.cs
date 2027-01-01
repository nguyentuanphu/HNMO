// <copyright file="CaseInsensitiveNameIndexPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real-PostgreSQL verification for <see cref="PostgresBootstrap"/> case-insensitive unique name indexes:
/// concurrent non-transactional creation, <c>INVALID</c> index recovery, duplicate detection + non-silent host report,
/// and advisory-lock concurrency safety. Runs against <c>HNMO_TEST_POSTGRES</c> or a disposable PostgreSQL cluster
/// started from <c>HNMO_TEST_POSTGRES_BIN</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class CaseInsensitiveNameIndexPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "hnmo-idx-test";

    private string? _tempPgFolder;
    private string? _pgBin;
    private string? _baseConnectionString;

    [OneTimeSetUp]
    public void EnsurePostgresAvailable()
    {
        var configuredConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (!string.IsNullOrWhiteSpace(configuredConn))
        {
            this._baseConnectionString = configuredConn;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        if (string.IsNullOrWhiteSpace(bin)
            || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL name index tests.");
            return;
        }

        this._pgBin = bin;
        this._tempPgFolder = Path.Combine(Path.GetTempPath(), $"hnmo-name-idx-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._tempPgFolder, "data");
        Directory.CreateDirectory(this._tempPgFolder);

        var pwFile = Path.Combine(this._tempPgFolder, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);
        RunPgTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");

        var port = AllocateFreePort();
        var logFile = Path.Combine(this._tempPgFolder, "postgres.log");
        var socketSetting = OperatingSystem.IsWindows() ? string.Empty : $" -c unix_socket_directories='{this._tempPgFolder}'";
        RunPgTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", logFile, "-o", $"-p {port} -c listen_addresses=127.0.0.1{socketSetting}", "-w", "-t", "60");

        this._baseConnectionString = $"Host=127.0.0.1;Port={port};Username=postgres;Password={TestPassword};Database=postgres;Command Timeout=120;";
    }

    [OneTimeTearDown]
    public void StopTempPostgres()
    {
        NpgsqlConnection.ClearAllPools();
        if (this._tempPgFolder is not null && this._pgBin is not null)
        {
            var dataDir = Path.Combine(this._tempPgFolder, "data");
            if (File.Exists(Path.Combine(dataDir, "postmaster.pid")))
            {
                RunPgTool(this._pgBin, "pg_ctl", "stop", "-D", dataDir, "-m", "fast", "-w", "-t", "30");
            }

            try
            {
                Directory.Delete(this._tempPgFolder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    [Test]
    public async Task FreshBootstrap_CreatesValidCaseInsensitiveUniqueIndexesConcurrentlyAndAllowsTemplatesAndBotsAsync()
    {
        using var db = await this.CreateIsolatedDatabaseAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);

        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.AccountLoginLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.CharacterNameLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "guild", PostgresBootstrap.GuildNameLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await PostgresBootstrap.GetDuplicateReportAsync(db.ConnectionString).ConfigureAwait(false), Is.Null);

        // Player account case collision fails at the DB constraint level (23505).
        await InsertAccountAsync(conn, Guid.NewGuid(), "Alice", isTemplate: false, isBot: false).ConfigureAwait(false);
        var accountEx = Assert.ThrowsAsync<PostgresException>(() =>
            InsertAccountAsync(conn, Guid.NewGuid(), "alice", isTemplate: false, isBot: false));
        Assert.That(accountEx!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));

        // Partial predicate WHERE NOT "IsTemplate" AND NOT "IsBot" allows templates/bots to coexist with matching names.
        await InsertAccountAsync(conn, Guid.NewGuid(), "TplUser", isTemplate: true, isBot: false).ConfigureAwait(false);
        await InsertAccountAsync(conn, Guid.NewGuid(), "tpluser", isTemplate: false, isBot: true).ConfigureAwait(false);

        // Character & Guild lowercase uniqueness enforced on PostgreSQL.
        var guild1 = Guid.NewGuid();
        var guild2 = Guid.NewGuid();
        await InsertGuildAsync(conn, guild1, "Knights").ConfigureAwait(false);
        var guildEx = Assert.ThrowsAsync<PostgresException>(() => InsertGuildAsync(conn, guild2, "knights"));
        Assert.That(guildEx!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));

        var accId = Guid.NewGuid();
        await InsertAccountAsync(conn, accId, "CharOwner", isTemplate: false, isBot: false).ConfigureAwait(false);
        await InsertCharacterAsync(conn, Guid.NewGuid(), accId, "HeroOne").ConfigureAwait(false);
        var charEx = Assert.ThrowsAsync<PostgresException>(() => InsertCharacterAsync(conn, Guid.NewGuid(), accId, "heroone"));
        Assert.That(charEx!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    [Test]
    public async Task InvalidIndexRecovery_DropsInvalidIndexConcurrentlyAndRecreatesValidAsync()
    {
        using var db = await this.CreateIsolatedDatabaseAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);

        // Drop valid index, seed temporary case duplicates, and run CREATE UNIQUE INDEX CONCURRENTLY so PG leaves an INVALID index.
        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS data.{PostgresBootstrap.CharacterNameLowerIndexName};").ConfigureAwait(false);
        var accId = Guid.NewGuid();
        var ch1 = Guid.NewGuid();
        var ch2 = Guid.NewGuid();
        await InsertAccountAsync(conn, accId, "RaceOwner", isTemplate: false, isBot: false).ConfigureAwait(false);
        await InsertCharacterAsync(conn, ch1, accId, "DupRace").ConfigureAwait(false);
        await InsertCharacterAsync(conn, ch2, accId, "duprace").ConfigureAwait(false);

        Assert.ThrowsAsync<PostgresException>(() =>
            ExecuteSqlAsync(conn, $"CREATE UNIQUE INDEX CONCURRENTLY {PostgresBootstrap.CharacterNameLowerIndexName} ON data.\"Character\" (lower(\"Name\"));"));
        Assert.That(await IsIndexInvalidAsync(conn, "data", PostgresBootstrap.CharacterNameLowerIndexName).ConfigureAwait(false), Is.True, "PostgreSQL should mark failed CONCURRENTLY index as INVALID.");

        // Resolve the conflicting row and verify PostgresBootstrap recovers by dropping INVALID CONCURRENTLY and recreating valid.
        await ExecuteSqlAsync(conn, "DELETE FROM data.\"Character\" WHERE \"Id\" = @id;", ("id", ch2)).ConfigureAwait(false);
        var logger = new RecordingLogger();
        var report = await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(db.ConnectionString, logger).ConfigureAwait(false);

        Assert.That(report.Issues, Is.Empty);
        Assert.That(await IsIndexInvalidAsync(conn, "data", PostgresBootstrap.CharacterNameLowerIndexName).ConfigureAwait(false), Is.False);
        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.CharacterNameLowerIndexName).ConfigureAwait(false), Is.True);
    }

    [Test]
    public async Task PreExistingDuplicates_DoNotCrashStartup_AndPublishDuplicateHostReportAndWarningAsync()
    {
        using var db = await this.CreateIsolatedDatabaseAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);

        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS data.{PostgresBootstrap.AccountLoginLowerIndexName};").ConfigureAwait(false);
        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS data.{PostgresBootstrap.CharacterNameLowerIndexName};").ConfigureAwait(false);
        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS guild.{PostgresBootstrap.GuildNameLowerIndexName};").ConfigureAwait(false);

        var a1 = Guid.NewGuid();
        var a2 = Guid.NewGuid();
        await InsertAccountAsync(conn, a1, "Alice", isTemplate: false, isBot: false).ConfigureAwait(false);
        await InsertAccountAsync(conn, a2, "alice", isTemplate: false, isBot: false).ConfigureAwait(false);
        // Templates/bots sharing names must be ignored by the Account duplicate scan.
        await InsertAccountAsync(conn, Guid.NewGuid(), "BotName", isTemplate: false, isBot: true).ConfigureAwait(false);
        await InsertAccountAsync(conn, Guid.NewGuid(), "botname", isTemplate: true, isBot: false).ConfigureAwait(false);

        var c2 = Guid.NewGuid();
        await InsertCharacterAsync(conn, Guid.NewGuid(), a1, "HeroDup").ConfigureAwait(false);
        await InsertCharacterAsync(conn, c2, a2, "herodup").ConfigureAwait(false);

        var g2 = Guid.NewGuid();
        await InsertGuildAsync(conn, Guid.NewGuid(), "GuildDup").ConfigureAwait(false);
        await InsertGuildAsync(conn, g2, "guilddup").ConfigureAwait(false);

        var logger = new RecordingLogger();
        var report = await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(db.ConnectionString, logger).ConfigureAwait(false);

        Assert.That(report.Issues.Select(i => i.Scope), Is.EquivalentTo(new[] { "Account", "Character", "Guild" }));
        var accountIssue = report.Issues.Single(i => i.Scope == "Account");
        Assert.That(accountIssue.DuplicateGroupCount, Is.EqualTo(1));
        Assert.That(accountIssue.ConflictingRowCount, Is.EqualTo(2));
        Assert.That(accountIssue.Samples.Select(s => s.LoweredName), Is.EqualTo(new[] { "alice" }));
        Assert.That(logger.WarningMessages.Any(m => m.Contains(PostgresBootstrap.AccountLoginLowerIndexName, StringComparison.Ordinal)), Is.True);

        var persisted = await PostgresBootstrap.GetDuplicateReportAsync(db.ConnectionString).ConfigureAwait(false);
        Assert.That(persisted, Is.Not.Null);
        Assert.That(persisted!.Issues, Has.Count.EqualTo(3));

        // Clean up duplicates and re-run: indexes are created CONCURRENTLY and the duplicate report clears cleanly.
        await ExecuteSqlAsync(conn, "DELETE FROM data.\"Character\" WHERE \"Id\" = @id;", ("id", c2)).ConfigureAwait(false);
        await ExecuteSqlAsync(conn, "DELETE FROM data.\"Account\" WHERE \"Id\" = @id;", ("id", a2)).ConfigureAwait(false);
        await ExecuteSqlAsync(conn, "DELETE FROM guild.\"Guild\" WHERE \"Id\" = @id;", ("id", g2)).ConfigureAwait(false);

        var cleanReport = await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(db.ConnectionString, logger).ConfigureAwait(false);
        Assert.That(cleanReport.Issues, Is.Empty);
        Assert.That(await PostgresBootstrap.GetDuplicateReportAsync(db.ConnectionString).ConfigureAwait(false), Is.Null);
        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.AccountLoginLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.CharacterNameLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "guild", PostgresBootstrap.GuildNameLowerIndexName).ConfigureAwait(false), Is.True);
    }

    [Test]
    public async Task ConcurrentBootstrapEnsure_SerializesUnderAdvisoryLockWithoutCatalogErrorsAsync()
    {
        using var db = await this.CreateIsolatedDatabaseAsync().ConfigureAwait(false);
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS data.{PostgresBootstrap.AccountLoginLowerIndexName};").ConfigureAwait(false);
        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS data.{PostgresBootstrap.CharacterNameLowerIndexName};").ConfigureAwait(false);
        await ExecuteSqlAsync(conn, $"DROP INDEX IF EXISTS guild.{PostgresBootstrap.GuildNameLowerIndexName};").ConfigureAwait(false);

        var reports = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(db.ConnectionString))).ConfigureAwait(false);

        Assert.That(reports.All(r => r.Issues.Count == 0), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.AccountLoginLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "data", PostgresBootstrap.CharacterNameLowerIndexName).ConfigureAwait(false), Is.True);
        Assert.That(await IsIndexValidAsync(conn, "guild", PostgresBootstrap.GuildNameLowerIndexName).ConfigureAwait(false), Is.True);
    }

    private async Task<IsolatedDatabaseScope> CreateIsolatedDatabaseAsync()
    {
        var server = new NpgsqlConnectionStringBuilder(this._baseConnectionString!);
        var dbName = $"hnmo_idx_{Guid.NewGuid():N}"[..24];
        var dbConn = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = dbName }.ConnectionString;
        var provider = ConnectionConfigurator.UseTemporarily(new SingleDatabaseProvider(dbConn));
        PostgresBootstrap.ResetCacheForTests();
        return new IsolatedDatabaseScope(this._baseConnectionString!, dbName, dbConn, provider);
    }

    private static async Task<bool> IsIndexValidAsync(NpgsqlConnection conn, string schema, string indexName)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(BOOL_AND(i.indisvalid AND i.indisunique), false)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @schema AND c.relname = @indexName;
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.Parameters.AddWithValue("indexName", indexName);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true && await IndexExistsAsync(conn, schema, indexName).ConfigureAwait(false);
    }

    private static async Task<bool> IsIndexInvalidAsync(NpgsqlConnection conn, string schema, string indexName)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_index i
                JOIN pg_class c ON c.oid = i.indexrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = @schema AND c.relname = @indexName AND NOT i.indisvalid
            );
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.Parameters.AddWithValue("indexName", indexName);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true;
    }

    private static async Task<bool> IndexExistsAsync(NpgsqlConnection conn, string schema, string indexName)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = @schema AND c.relname = @indexName AND c.relkind = 'i'
            );
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.Parameters.AddWithValue("indexName", indexName);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true;
    }

    private static readonly Guid TestCharacterClassId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private static async Task InsertAccountAsync(NpgsqlConnection conn, Guid id, string loginName, bool isTemplate, bool isBot)
    {
        await ExecuteSqlAsync(
            conn,
            """
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsNetworkObservationActive", "IsTemplate", "IsBot", "LanguageIsoCode", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES (@id, @login, 'hash', 'sec', '', now() AT TIME ZONE 'utc', 0, 0, false, false, @tpl, @bot, 'en', '', 0, 0, 0);
            """,
            ("id", id),
            ("login", loginName),
            ("tpl", isTemplate),
            ("bot", isBot)).ConfigureAwait(false);
    }

    private static async Task InsertCharacterAsync(NpgsqlConnection conn, Guid id, Guid accountId, string name)
    {
        await ExecuteSqlAsync(
            conn,
            """
            INSERT INTO config."CharacterClass" ("Id", "CanGetCreated", "CreationAllowedFlag", "FruitCalculation", "IntroducedIn", "IsActive", "IsMasterClass", "LevelRequirementByCreation", "LevelWarpRequirementReductionPercent", "Name", "Number")
            VALUES (@clsId, true, 0, 0, 0, true, false, 1, 0, 'TestDK', 16)
            ON CONFLICT ("Id") DO NOTHING;
            """,
            ("clsId", TestCharacterClassId)).ConfigureAwait(false);

        await ExecuteSqlAsync(
            conn,
            """
            INSERT INTO data."Character" ("Id", "AccountId", "CharacterClassId", "Name", "CharacterSlot", "CreateDate", "Experience", "MasterExperience", "LevelUpPoints", "MasterLevelUpPoints", "PositionX", "PositionY", "PlayerKillCount", "StateRemainingSeconds", "State", "CharacterStatus", "Pose", "UsedFruitPoints", "UsedNegFruitPoints", "InventoryExtensions", "IsStoreOpened")
            VALUES (@id, @acc, @clsId, @name, (SELECT COUNT(*) FROM data."Character" WHERE "AccountId" = @acc), now() AT TIME ZONE 'utc', 0, 0, 0, 0, 125, 125, 0, 0, 0, 0, 0, 0, 0, 0, false);
            """,
            ("id", id),
            ("acc", accountId),
            ("clsId", TestCharacterClassId),
            ("name", name)).ConfigureAwait(false);
    }

    private static async Task InsertGuildAsync(NpgsqlConnection conn, Guid id, string name)
    {
        await ExecuteSqlAsync(
            conn,
            """
            INSERT INTO guild."Guild" ("Id", "Name", "Score")
            VALUES (@id, @name, 0);
            """,
            ("id", id),
            ("name", name)).ConfigureAwait(false);
    }

    private static async Task ExecuteSqlAsync(NpgsqlConnection conn, string sql, params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void RunPgTool(string bin, string tool, params string[] arguments)
    {
        var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            Assert.Fail($"{tool} failed ({process.ExitCode}): {stderr.Result}{stdout.Result}");
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> WarningMessages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.WarningMessages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class SingleDatabaseProvider(string connectionString) : IDatabaseConnectionSettingProvider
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

    private sealed class IsolatedDatabaseScope(string baseConnectionString, string dbName, string connectionString, IDisposable configScope) : IDisposable
    {
        public string ConnectionString { get; } = connectionString;

        public void Dispose()
        {
            try
            {
                configScope.Dispose();
                NameDuplicateReportStore.Clear(this.ConnectionString);
                NpgsqlConnection.ClearAllPools();
                using var conn = new NpgsqlConnection(baseConnectionString);
                conn.Open();
                using var terminate = conn.CreateCommand();
                terminate.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();";
                terminate.Parameters.AddWithValue("db", dbName);
                terminate.ExecuteNonQuery();

                using var drop = conn.CreateCommand();
                drop.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\";";
                drop.ExecuteNonQuery();
            }
            catch
            {
            }
        }
    }
}
