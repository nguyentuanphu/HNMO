// <copyright file="PostgresBootstrapCaseConflictTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real PostgreSQL upgrade-safety tests for <see cref="PostgresBootstrap"/> verifying case-duplicate
/// <c>data."Account"."LoginName"</c> handling, <c>GRANT</c> preservation under <c>23505</c>, count-only
/// EN/VI warnings, Admin Panel notice population/clearing, and all-realm (<c>S6/S9/Arena/Classic</c>) behavior.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PostgresBootstrapCaseConflictTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "hnmo_case_pg_test_pw";

    private readonly System.Collections.Generic.List<string> _createdDatabases = [];
    private string? _baseConnString;
    private string? _maintenanceConnString;
    private string? _pgBinDir;
    private string? _pgTempDir;
    private int _pgPort;
    private bool _ownsPostgresInstance;

    /// <summary>
    /// Resolves <c>HNMO_TEST_POSTGRES</c> or launches a disposable PostgreSQL instance from <c>HNMO_TEST_POSTGRES_BIN</c>.
    /// </summary>
    [OneTimeSetUp]
    public void SetUpPostgres()
    {
        var existingConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.Equals(existingConn?.Trim(), "1", StringComparison.Ordinal))
        {
            existingConn = PersistenceContextProvider.ResolveConnectionString();
        }

        if (!string.IsNullOrWhiteSpace(existingConn))
        {
            this._baseConnString = existingConn;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(existingConn)
            {
                Database = "postgres",
                Pooling = false,
                CommandTimeout = 120,
            }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL case-conflict tests.");
        }

        this._pgBinDir = bin;
        this._pgPort = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-case-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {this._pgPort} -c listen_addresses=127.0.0.1 -c max_connections=200 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = this._pgPort,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 120,
        };
        this._maintenanceConnString = builder.ConnectionString;
        this._baseConnString = this._maintenanceConnString;
    }

    /// <summary>Resets bootstrap schema cache and conflict notice state before each test.</summary>
    [SetUp]
    public void SetUp() => PostgresBootstrap.ResetCacheForTests();

    /// <summary>Clears bootstrap schema cache and conflict notice state after each test.</summary>
    [TearDown]
    public void TearDown() => PostgresBootstrap.ResetCacheForTests();

    /// <summary>Drops test databases and stops any ephemeral PostgreSQL server created by this fixture.</summary>
    /// <returns>The async task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
        {
            foreach (var db in this._createdDatabases)
            {
                try
                {
                    await ExecuteNonQueryAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }

        if (this._ownsPostgresInstance && !string.IsNullOrWhiteSpace(this._pgBinDir) && !string.IsNullOrWhiteSpace(this._pgTempDir))
        {
            try
            {
                RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", Path.Combine(this._pgTempDir, "data"), "-m", "immediate", "-w", "-t", "30");
            }
            catch
            {
            }

            try
            {
                Directory.Delete(this._pgTempDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Verifies that an upgrading database with pre-existing case-duplicate accounts (<c>Test1</c> and <c>test1</c>)
    /// boots cleanly, keeps schema/table GRANTs intact, logs a count-only EN/VI warning with zero login names,
    /// populates Admin Panel case-conflict notices without secondary realms clearing them, creates
    /// <c>ix_account_login_name_lower</c> automatically once resolved, and enforces case-insensitive checks cleanly.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task UpgradeWithPreExistingCaseDuplicateLogins_SucceedsPreservesGrantsLogsCountOnlyAndResolvesOnRenameAsync()
    {
        var sharedDb = "hnmo_s6_dup_" + Guid.NewGuid().ToString("N")[..10];
        var s9Db = "hnmo_s9_dup_" + Guid.NewGuid().ToString("N")[..10];
        this._createdDatabases.Add(sharedDb);
        this._createdDatabases.Add(s9Db);
        await ExecuteNonQueryAsync(this._maintenanceConnString!, $"CREATE DATABASE \"{sharedDb}\";").ConfigureAwait(false);
        await ExecuteNonQueryAsync(this._maintenanceConnString!, $"CREATE DATABASE \"{s9Db}\";").ConfigureAwait(false);

        var sharedConn = this.BuildDbConn(sharedDb);
        var s9Conn = this.BuildDbConn(s9Db);

        await using (var migrationCtx = new EntityDataContext { ConnectionStringOverride = sharedConn })
        {
            await migrationCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        await using (var s9MigrationCtx = new EntityDataContext { ConnectionStringOverride = s9Conn })
        {
            await s9MigrationCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        // Ensure role 'account' exists so GRANT verification proves 23505 never rolls back GRANTs.
        await ExecuteNonQueryAsync(
            sharedConn,
            """
            DO $$
            BEGIN
                CREATE ROLE account;
            EXCEPTION WHEN duplicate_object THEN
                NULL;
            END
            $$;
            """).ConfigureAwait(false);

        // Seed pre-upgrade case-duplicate real accounts + ignored bot duplicates + clean secondary mirror.
        await InsertRawAccountAsync(sharedConn, "Test1", isTemplate: false, isBot: false).ConfigureAwait(false);
        await InsertRawAccountAsync(sharedConn, "test1", isTemplate: false, isBot: false).ConfigureAwait(false);
        await InsertRawAccountAsync(sharedConn, "BotDup", isTemplate: false, isBot: true).ConfigureAwait(false);
        await InsertRawAccountAsync(sharedConn, "botdup", isTemplate: false, isBot: true).ConfigureAwait(false);
        await InsertRawAccountAsync(s9Conn, "mirror1", isTemplate: false, isBot: false).ConfigureAwait(false);

        var logger = new RecordingLogger();

        // 1. Bootstrap upgrading shared DB with duplicates: must succeed, keep GRANTs, skip index, log counts only, set Admin notice.
        await PostgresBootstrap.EnsureSharedSchemaAsync(sharedConn, logger).ConfigureAwait(false);

        var idxBeforeRename = await IndexExistsAsync(sharedConn).ConfigureAwait(false);
        var grantsBeforeRename = await AccountRoleHasGrantsAsync(sharedConn).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(idxBeforeRename, Is.False, "Unique index must not be created while case duplicates exist.");
            Assert.That(grantsBeforeRename, Is.True, "Schema and table GRANTs to role 'account' must commit intact.");
        });

        Assert.That(logger.Warnings, Has.Count.EqualTo(1));
        var warning = logger.Warnings[0];
        Assert.Multiple(() =>
        {
            Assert.That(warning, Does.Contain("2"), "Warning must report clashing account count.");
            Assert.That(warning, Does.Contain("1"), "Warning must report clashing group count.");
            Assert.That(warning, Does.Not.Contain("Test1").IgnoreCase, "Server logs must never disclose player login names.");
            Assert.That(warning, Does.Not.Contain("BotDup").IgnoreCase);
        });

        var conflicts = SharedAccountHealth.CurrentCaseConflicts;
        Assert.That(conflicts, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(conflicts!.GroupCount, Is.EqualTo(1));
            Assert.That(conflicts.ClashingLogins, Is.EquivalentTo(new[] { "Test1", "test1" }));
        });

        // 2. Direct SQL execution of the isolated sub-block alongside GRANTs must also survive 23505 cleanly without rolling back GRANTs.
        await ExecuteNonQueryAsync(
            sharedConn,
            """
            BEGIN;
            DROP SCHEMA IF EXISTS hnmo CASCADE;
            """
            + PostgresBootstrap.SharedSchemaSql
            + PostgresBootstrap.AccountLoginIndexSubBlockSql
            + "\nCOMMIT;").ConfigureAwait(false);
        Assert.That(await IndexExistsAsync(sharedConn).ConfigureAwait(false), Is.False);
        Assert.That(await AccountRoleHasGrantsAsync(sharedConn).ConfigureAwait(false), Is.True);

        // 3. Secondary realms (Season 9 / Arena / Classic) running EnsureSharedSchema on their own clean local DB must succeed
        // and must NOT clear the shared DB's unresolved Admin Panel notice.
        await PostgresBootstrap.EnsureSharedSchemaAsync(s9Conn, logger).ConfigureAwait(false);
        Assert.That(await IndexExistsAsync(s9Conn).ConfigureAwait(false), Is.True);
        Assert.That(SharedAccountHealth.CurrentCaseConflicts, Is.Not.Null);
        Assert.That(SharedAccountHealth.CurrentCaseConflicts!.ClashingLogins, Is.EquivalentTo(new[] { "Test1", "test1" }));

        // 4. Case-clashing lookups refuse fail-closed with bilingual EN/VI guidance while duplicate index is pending; clean S9 accounts resolve normally.
        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseProvider(sharedConn)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            using var ctx = provider.CreateNewPlayerContext(new HNMO.Persistence.EntityFramework.Model.GameConfiguration());
            var conflictEx = Assert.ThrowsAsync<AccountLoginCaseConflictException>(async () => await ctx.GetAccountByLoginNameAsync("TEST1").ConfigureAwait(false));
            Assert.That(conflictEx!.Message, Does.Contain("rename").IgnoreCase);
            Assert.That(conflictEx.Message, Does.Contain("đổi tên").IgnoreCase);
        }

        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseProvider(s9Conn)))
        {
            var s9Provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            using var s9Ctx = s9Provider.CreateNewPlayerContext(new HNMO.Persistence.EntityFramework.Model.GameConfiguration());
            Assert.That(await s9Ctx.GetAccountByLoginNameAsync("MIRROR1").ConfigureAwait(false), Is.Not.Null);
        }

        // 5. Host renames one clashing account manually -> next EnsureSharedSchema call (even without clearing cache) creates the index and clears notice.
        await ExecuteNonQueryAsync(sharedConn, """UPDATE data."Account" SET "LoginName" = 'Test1_alt' WHERE "LoginName" = 'Test1';""").ConfigureAwait(false);
        await PostgresBootstrap.EnsureSharedSchemaAsync(sharedConn, logger).ConfigureAwait(false);

        Assert.That(await IndexExistsAsync(sharedConn).ConfigureAwait(false), Is.True, "Index must be created automatically once duplicates are resolved.");
        Assert.That(SharedAccountHealth.CurrentCaseConflicts, Is.Null, "Admin Panel case-conflict notice must clear automatically once resolved.");

        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseProvider(sharedConn)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            using var ctx = provider.CreateNewPlayerContext(new HNMO.Persistence.EntityFramework.Model.GameConfiguration());
            Assert.That(await ctx.GetAccountByLoginNameAsync("TEST1").ConfigureAwait(false), Is.Not.Null);
        }

        // 6. Inserting a duplicate differing only by case is now rejected by PostgreSQL index ix_account_login_name_lower (23505).
        var ex = Assert.ThrowsAsync<PostgresException>(() => InsertRawAccountAsync(sharedConn, "TEST1", isTemplate: false, isBot: false));
        Assert.That(ex!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    /// <summary>
    /// Verifies that a clean database creates <c>ix_account_login_name_lower</c> with zero warnings/notices,
    /// and that calling <see cref="PostgresBootstrap.EnsureSharedSchemaAsync(string, ILogger?, CancellationToken)"/>
    /// before EF migrations run does not permanently cache away future index creation.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task CleanDatabase_AndPreMigrationBootstrap_CreateIndexWithZeroNoticeAsync()
    {
        var db = "hnmo_clean_idx_" + Guid.NewGuid().ToString("N")[..10];
        this._createdDatabases.Add(db);
        await ExecuteNonQueryAsync(this._maintenanceConnString!, $"CREATE DATABASE \"{db}\";").ConfigureAwait(false);
        var connStr = this.BuildDbConn(db);

        var logger = new RecordingLogger();

        // Pre-migration bootstrap: data."Account" does not exist yet.
        await PostgresBootstrap.EnsureSharedSchemaAsync(connStr, logger).ConfigureAwait(false);
        Assert.That(logger.Warnings, Is.Empty);
        Assert.That(SharedAccountHealth.CurrentCaseConflicts, Is.Null);

        // Migrate schema and seed clean accounts.
        await using (var migrationCtx = new EntityDataContext { ConnectionStringOverride = connStr })
        {
            await migrationCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        await InsertRawAccountAsync(connStr, "alpha", isTemplate: false, isBot: false).ConfigureAwait(false);
        await InsertRawAccountAsync(connStr, "beta", isTemplate: false, isBot: false).ConfigureAwait(false);

        // Subsequent EnsureSharedSchema call (same process, without cache reset) must create ix_account_login_name_lower cleanly.
        await PostgresBootstrap.EnsureSharedSchemaAsync(connStr, logger).ConfigureAwait(false);
        var cleanIdxExists = await IndexExistsAsync(connStr).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(cleanIdxExists, Is.True);
            Assert.That(logger.Warnings, Is.Empty);
            Assert.That(SharedAccountHealth.CurrentCaseConflicts, Is.Null);
        });
    }

    private string BuildDbConn(string databaseName)
        => new NpgsqlConnectionStringBuilder(this._baseConnString!)
        {
            Database = databaseName,
            Pooling = false,
            CommandTimeout = 120,
        }.ConnectionString;

    private static async Task<bool> IndexExistsAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """SELECT to_regclass('data.ix_account_login_name_lower') IS NOT NULL;""";
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true;
    }

    private static async Task<bool> AccountRoleHasGrantsAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT has_schema_privilege('account', 'hnmo', 'USAGE')
               AND has_table_privilege('account', 'hnmo.player_feature_state', 'SELECT')
               AND has_table_privilege('account', 'hnmo.player_feature_state', 'INSERT')
               AND has_table_privilege('account', 'hnmo.player_feature_state', 'UPDATE')
               AND has_table_privilege('account', 'hnmo.player_feature_state', 'DELETE');
            """;
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true;
    }

    private static async Task InsertRawAccountAsync(string connStr, string loginName, bool isTemplate, bool isBot)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO data."Account"
                ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "VaultPassword", "IsVaultExtended", "IsTemplate", "IsBot", "LanguageIsoCode", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES
                (@id, @login, 'hash', '1234', '', NOW(), 0, 0, '', false, @tmpl, @bot, 'en', 0, 0, 0);
            """;
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("login", loginName);
        cmd.Parameters.AddWithValue("tmpl", isTemplate);
        cmd.Parameters.AddWithValue("bot", isBot);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task ExecuteNonQueryAsync(string connStr, string sql)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static int FindFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void RunTool(string binDir, string toolName, params string[] args)
    {
        var exe = Path.Combine(binDir, OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName);
        // pg_ctl spawns long-lived postgres child processes that inherit redirected pipes on Windows.
        var redirect = !string.Equals(toolName, "pg_ctl", StringComparison.OrdinalIgnoreCase);
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {exe}.");
        var stdout = redirect ? proc.StandardOutput.ReadToEndAsync() : Task.FromResult(string.Empty);
        var stderr = redirect ? proc.StandardError.ReadToEndAsync() : Task.FromResult(string.Empty);
        if (!proc.WaitForExit(300_000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            throw new TimeoutException($"{toolName} timed out after 300s.");
        }

        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"{toolName} exited {proc.ExitCode}: {stdout.Result}\n{stderr.Result}");
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public System.Collections.Generic.List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class SingleDatabaseProvider(string connStr) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connStr, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connStr, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
