// <copyright file="SecondaryPostgresStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real-PostgreSQL startup regression tests for:
/// <list type="bullet">
/// <item><description>N1: Secondary realms (Season 9 / Arena) completing <c>EnsureSharedSchemaMigratedAsync</c> and opening ports without deadlocking <c>PostgresBootstrap.ProcessGate</c>, both when Season 6.3 is off and when Season 6.3 is on.</description></item>
/// <item><description>N2: Turning Season 6.3 back on after a Season 9-only run populates <c>GameConfiguration</c> without dropping <c>hnmo</c> or losing shared accounts created while Season 6.3 was off.</description></item>
/// </list>
/// Uses <c>HNMO_TEST_POSTGRES</c> or spins up a temporary PostgreSQL instance from <c>HNMO_TEST_POSTGRES_BIN</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class SecondaryPostgresStartupTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "sec-pg-test-pw";

    private readonly List<string> _createdDatabases = [];
    private string? _pgTempDir;
    private string? _pgBinDir;
    private int _pgPort;
    private string _maintenanceConnString = string.Empty;
    private string _baseConnString = string.Empty;
    private bool _ownsPostgresInstance;

    /// <summary>
    /// Resolves <c>HNMO_TEST_POSTGRES</c> or starts an ephemeral real PostgreSQL server from <c>HNMO_TEST_POSTGRES_BIN</c>.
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
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL secondary startup tests.");
        }

        this._pgBinDir = bin;
        var pgReserved = new HashSet<int>();
        this._pgPort = AllocateDistinctPort(pgReserved, bridgeOffset: 0);
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-sec-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {this._pgPort} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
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

    /// <summary>
    /// Drops all temporary test databases and stops the ephemeral PostgreSQL server if owned.
    /// </summary>
    /// <returns>The cleanup task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                foreach (var dbName in this._createdDatabases)
                {
                    try
                    {
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"DROP DATABASE IF EXISTS \"{dbName}\"; SELECT 1;").ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            if (this._ownsPostgresInstance && this._pgBinDir is not null && this._pgTempDir is not null)
            {
                var dataDir = Path.Combine(this._pgTempDir, "data");
                if (File.Exists(Path.Combine(dataDir, "postmaster.pid")))
                {
                    try
                    {
                        RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", dataDir, "-m", "fast", "-w", "-t", "30");
                    }
                    catch
                    {
                    }
                }

                try
                {
                    Directory.Delete(this._pgTempDir, recursive: true);
                }
                catch
                {
                }
            }

            ResetStaticPersistenceRegistries();
        }
    }

    internal static void ResetStaticPersistenceRegistries()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        ItemSerials.Configure(null);
        ItemTraceRegistry.ResetForTests();
        ItemTraceRegistry.OnWriteProblem = null;
        GiftItemRegistry.ResetForTests();
        HNMO.Interfaces.AuctionStoreRegistry.ResetForTests();
        GmCommandLogRegistry.ResetForTests();
        DbLogRetentionRegistry.Current = null;
        ItemTraceScan.Configure(null);
        HNMO.GameLogic.PlugIns.Chat.ChatLog.PersistentSink = null;
        HNMO.GameLogic.PlugIns.GiftCodes.GiftCodesPlugIn.ClearKnownContexts();
        PostgresBootstrap.ResetCacheForTests();
    }

    /// <summary>
    /// N1: <see cref="PostgresSharedAccountStore.EnsureSharedSchemaMigratedAsync"/> must never deadlock on
    /// <c>PostgresBootstrap.ProcessGate</c>, and real secondary <c>HNMO.Startup</c> (<c>HNMO_SEASON=s9</c> / <c>classic</c>)
    /// processes must initialize and open ports with both Season 6.3 off and Season 6.3 on.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondarySeasonNine_RealPostgres_StartsAndOpensPortsWithoutDeadlockAsync()
    {
        var dbBase = "hnmo_n1_" + Guid.NewGuid().ToString("N")[..10];
        var s9Db = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonNine, dbBase);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(s9Db);

        var sharedConn = this.BuildDatabaseConnectionString(dbBase);

        // 1. Direct EnsureSharedSchemaMigratedAsync on uncached shared database (fresh secondary process state).
        // Pass the timeout token directly so a ProcessGate deadlock cancels cleanly and releases the gate for subsequent tests.
        PostgresBootstrap.ResetCacheForTests();
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        using var deadlockCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await sharedStore.EnsureSharedSchemaMigratedAsync(deadlockCts.Token).ConfigureAwait(false);

        await using (var verifyConn = new NpgsqlConnection(sharedConn))
        {
            await verifyConn.OpenAsync().ConfigureAwait(false);
            await using var cmd = verifyConn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'hnmo' AND table_name = 'player_feature_state';";
            Assert.That(Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false)), Is.EqualTo(1));
        }

        // 2. Boot a real secondary HNMO.Startup process (S9) against real PostgreSQL with S6 off, then again with S6 on.
        await this.RunSecondaryProcessSmokeAsync(dbBase, s9Db, HnmoSeasonInstance.SeasonNine, seasonSixEnabled: false).ConfigureAwait(false);
        await this.RunSecondaryProcessSmokeAsync(dbBase, s9Db, HnmoSeasonInstance.SeasonNine, seasonSixEnabled: true).ConfigureAwait(false);
    }

    /// <summary>
    /// N1 (Classic): A real Classic 0.97d <c>HNMO.Startup</c> (<c>HNMO_SEASON=classic</c>) process boots cleanly
    /// against real PostgreSQL both standalone (<c>S6=off, S9=off, Classic=on</c>) and co-hosted (<c>S6=on</c>).
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryClassic_RealPostgres_StartsAndOpensPortsWithoutDeadlockAsync()
    {
        var dbBase = "hnmo_classic_n1_" + Guid.NewGuid().ToString("N")[..10];
        var classicDb = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, dbBase);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(classicDb);

        var sharedConn = this.BuildDatabaseConnectionString(dbBase);
        PostgresBootstrap.ResetCacheForTests();
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        using var deadlockCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await sharedStore.EnsureSharedSchemaMigratedAsync(deadlockCts.Token).ConfigureAwait(false);

        await this.RunSecondaryProcessSmokeAsync(dbBase, classicDb, HnmoSeasonInstance.Classic, seasonSixEnabled: false).ConfigureAwait(false);
        var coHostedSettings = new HostSettings { SeasonSixEnabled = true, ClassicEnabled = true };
        Assert.That(HNMO.Startup.Program.ShouldStartGameServersForCurrentSeason(coHostedSettings, HnmoSeasonInstance.Classic, isHubLinked: false), Is.False);
        Assert.That(HNMO.Startup.Program.ShouldStartGameServersForCurrentSeason(coHostedSettings, HnmoSeasonInstance.Classic, isHubLinked: true), Is.True);
    }

    /// <summary>
    /// i524: A real Classic <c>HNMO.Startup</c> process in host-login fallback mode (<c>DB_SEASON_USER</c>/<c>DB_SEASON_PW</c>
    /// set to owner login + <c>HNMO_DB_LOGIN_FALLBACK=1</c>) starts cleanly and stays alive even when <c>PUBLIC</c>
    /// connect privileges are revoked on both the shared and realm databases.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryClassic_HostLoginFallback_PublicRevoked_StartsAndOpensPortsWithout42501Async()
    {
        var dbBase = "hnmo_i524_fb_" + Guid.NewGuid().ToString("N")[..10];
        var classicDb = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, dbBase);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(classicDb);

        var sharedConn = this.BuildDatabaseConnectionString(dbBase);
        PostgresBootstrap.ResetCacheForTests();
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        using var deadlockCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await sharedStore.EnsureSharedSchemaMigratedAsync(deadlockCts.Token).ConfigureAwait(false);

        await this.RunSecondaryProcessSmokeAsync(
            dbBase,
            classicDb,
            HnmoSeasonInstance.Classic,
            seasonSixEnabled: false,
            hostLoginFallback: true).ConfigureAwait(false);
    }

    /// <summary>
    /// i524 (SCAN Batch 14 follow-up): A real Classic <c>HNMO.Startup</c> process in host-login fallback mode
    /// against a brand-new empty realm database (<c>--init-world</c>) with <c>PUBLIC</c> revoked creates the schema,
    /// seeds data, and opens ports without stopping on <c>HasActiveProcessLoginOverride</c> or <c>42501</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryClassic_HostLoginFallback_EmptyDb_PublicRevoked_CreatesSchemaAndStartsAsync()
    {
        var dbBase = "hnmo_i524_empty_" + Guid.NewGuid().ToString("N")[..10];
        var classicDb = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, dbBase);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(classicDb);

        var sharedConn = this.BuildDatabaseConnectionString(dbBase);
        PostgresBootstrap.ResetCacheForTests();
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        using var deadlockCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await sharedStore.EnsureSharedSchemaMigratedAsync(deadlockCts.Token).ConfigureAwait(false);

        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{classicDb}\"; SELECT 1;").ConfigureAwait(false);

        await this.RunSecondaryProcessSmokeAsync(
            dbBase,
            classicDb,
            HnmoSeasonInstance.Classic,
            seasonSixEnabled: false,
            hostLoginFallback: true,
            emptyRealmDatabase: true).ConfigureAwait(false);
    }

    /// <summary>
    /// i524 (SCAN Batch 14 follow-up): A real Classic <c>HNMO.Startup</c> process in host-login fallback mode
    /// against a realm database with a pending EF migration and <c>PUBLIC</c> revoked applies the pending migration
    /// and opens ports without stopping on <c>HasActiveProcessLoginOverride</c> or <c>42501</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryClassic_HostLoginFallback_PendingMigration_PublicRevoked_MigratesAndStartsAsync()
    {
        var dbBase = "hnmo_i524_mig_" + Guid.NewGuid().ToString("N")[..10];
        var classicDb = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, dbBase);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(classicDb);

        var sharedConn = this.BuildDatabaseConnectionString(dbBase);
        PostgresBootstrap.ResetCacheForTests();
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        using var deadlockCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await sharedStore.EnsureSharedSchemaMigratedAsync(deadlockCts.Token).ConfigureAwait(false);

        await this.RunSecondaryProcessSmokeAsync(
            dbBase,
            classicDb,
            HnmoSeasonInstance.Classic,
            seasonSixEnabled: false,
            hostLoginFallback: true,
            rollBackOneMigration: true).ConfigureAwait(false);
    }

    /// <summary>
    /// N2: When Season 6.3 turns back on after an S9-only run left <c>hnmo</c> migrated with shared accounts
    /// but zero <c>GameConfiguration</c> rows, Season 6.3 must initialize <c>GameConfiguration</c> without
    /// dropping the shared database or losing accounts created while Season 6.3 was off.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TurningSeasonSixOnAfterSeasonNineOnlyRun_InitializesGameConfigurationAndPreservesAccountsAsync()
    {
        var dbBase = "hnmo_n2_" + Guid.NewGuid().ToString("N")[..10];
        this._createdDatabases.Add(dbBase);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbBase}\"; SELECT 1;").ConfigureAwait(false);
        var sharedConn = this.BuildDatabaseConnectionString(dbBase);

        // Simulate state left by an S9-only run: EF migrations + hnmo shared schema applied, NO GameConfiguration.
        PostgresBootstrap.ResetCacheForTests();
        await using (var migrationContext = new EntityDataContext { ConnectionStringOverride = sharedConn })
        {
            await migrationContext.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(sharedConn).ConfigureAwait(false);

        // Seed a shared account created while S9 ran alone.
        var s9AccountId = Guid.NewGuid();
        const string s9Login = "s9solohero";
        await using (var conn = new NpgsqlConnection(sharedConn))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var insertCmd = conn.CreateCommand();
            insertCmd.CommandText = """
                INSERT INTO data."Account"
                    ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "VaultPassword", "IsVaultExtended", "IsTemplate", "IsBot", "LanguageIsoCode", "WCoinC", "WCoinP", "GoblinPoints")
                VALUES
                    (@id, @login, 'bcrypt-hash', '1234', 's9@example.com', NOW(), 0, 0, '', false, false, false, 'en', 750, 120, 45);
                """;
            insertCmd.Parameters.AddWithValue("id", s9AccountId);
            insertCmd.Parameters.AddWithValue("login", s9Login);
            await insertCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var originalCwd = Directory.GetCurrentDirectory();
        var tempRoot = Directory.CreateTempSubdirectory("hnmo-n2-s6-");
        using var connScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(sharedConn));
        try
        {
            var appSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(appSettings))
            {
                File.Copy(appSettings, Path.Combine(tempRoot.FullName, "appsettings.json"), overwrite: true);
            }

            Directory.SetCurrentDirectory(tempRoot.FullName);
            var providerCheck = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            Assert.That(await providerCheck.DatabaseExistsAsync().ConfigureAwait(false), Is.True, "Precondition: migrations exist after S9-only run.");
            Assert.That(await providerCheck.ConfigurationExistsAsync().ConfigureAwait(false), Is.False, "Precondition: GameConfiguration does not exist after S9-only run.");

            using var startup = new HNMO.Startup.Program();
            var prepareMethod = typeof(HNMO.Startup.Program).GetMethod("PrepareRepositoryProviderAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(nameof(HNMO.Startup.Program), "PrepareRepositoryProviderAsync");
            var prepareTask = (Task<HNMO.Persistence.IMigratableDatabaseContextProvider>)prepareMethod.Invoke(
                startup,
                [false, false, HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id, NullLoggerFactory.Instance, new NullChangeListener()])!;
            _ = await prepareTask.ConfigureAwait(false);

            Assert.That(
                await providerCheck.ConfigurationExistsAsync().ConfigureAwait(false),
                Is.True,
                "Turning Season 6.3 on must populate GameConfiguration even when S9 previously migrated hnmo.");

            await using var verifyConn = new NpgsqlConnection(sharedConn);
            await verifyConn.OpenAsync().ConfigureAwait(false);
            await using var checkCmd = verifyConn.CreateCommand();
            checkCmd.CommandText = """
                SELECT "WCoinC" FROM data."Account" WHERE "Id" = @id AND "LoginName" = @login;
                """;
            checkCmd.Parameters.AddWithValue("id", s9AccountId);
            checkCmd.Parameters.AddWithValue("login", s9Login);
            var coins = await checkCmd.ExecuteScalarAsync().ConfigureAwait(false);
            Assert.That(coins, Is.Not.Null, "Shared Account created during S9-only run must NOT be dropped or lost.");
            Assert.That(Convert.ToInt32(coins), Is.EqualTo(750));
        }
        finally
        {
            ResetStaticPersistenceRegistries();
            Directory.SetCurrentDirectory(originalCwd);
            try
            {
                tempRoot.Delete(recursive: true);
            }
            catch
            {
            }
        }
    }

    private async Task RunSecondaryProcessSmokeAsync(
        string dbBase,
        string realmDb,
        string seasonKey,
        bool seasonSixEnabled,
        bool hostLoginFallback = false,
        bool emptyRealmDatabase = false,
        bool rollBackOneMigration = false)
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-sec-proc-");
        var settingsPath = Path.Combine(tempDir.FullName, HostSettingsStore.FileName);
        var builder = new NpgsqlConnectionStringBuilder(this._baseConnString);
        var reservedPorts = new HashSet<int>();
        if (builder.Port > 0)
        {
            reservedPorts.Add(builder.Port);
        }

        var bridgeOffset = ProxyHeader.BridgePortOffset;
        var (adminBasePort, realmAdminPort) = AllocateAdminPorts(seasonKey, reservedPorts);
        var connectPortClassic = AllocateDistinctPort(reservedPorts, bridgeOffset);
        var connectPortWeb = AllocateDistinctPort(reservedPorts, bridgeOffset);
        var chatPort = AllocateDistinctPort(reservedPorts, bridgeOffset);
        if (seasonSixEnabled && seasonKey == HnmoSeasonInstance.SeasonNine)
        {
            // Under i312 H2, settings JSON shape alone never grants grandfathering. Seed the OS-protected
            // once-only grandfather record for this isolated temp save directory so the child process admits S6+S9,
            // and remove it in finally so tests never permanently leak seal files into ProgramData/var.
            // (An in-process StoreDirectoryOverrideForTests cannot be used here because dotnet HNMO.Startup.dll
            // runs as a separate child process that reads the OS default grandfather-seal directory.)
            var granted = GrandfatherSealStore.EvaluateOrRecordFirstStart(
                tempDir.FullName,
                static _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
            Assert.That(granted, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }), DescribeSealDirectories);
            Assert.That(GrandfatherSealStore.IsChecked(tempDir.FullName), Is.True, DescribeSealDirectories);
        }

        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            DatabaseHost = builder.Host ?? "127.0.0.1",
            DatabasePort = builder.Port,
            DatabaseName = dbBase,
            DatabaseUser = builder.Username ?? "postgres",
            DatabasePassword = builder.Password ?? TestPassword,
            AdminPort = adminBasePort,
            ConnectServerPort = connectPortWeb,
            SeasonSixEnabled = seasonSixEnabled,
            SeasonNineEnabled = seasonKey == HnmoSeasonInstance.SeasonNine,
            ArenaEnabled = false,
            ClassicEnabled = seasonKey == HnmoSeasonInstance.Classic,
        });

        var initVersionId = seasonKey == HnmoSeasonInstance.Classic
            ? HNMO.Persistence.Initialization.Version097d.DataInitialization.Id
            : HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id;
        var realmConn = this.BuildDatabaseConnectionString(realmDb);
        string? previousLastMigration = null;
        if (!emptyRealmDatabase)
        {
            using (ConnectionConfigurator.UseTemporarily(new RoleAwareDatabaseSettingProvider(realmConn, TestPassword)))
            {
                try
                {
                    var realmCheck = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
                    if (!await realmCheck.ConfigurationExistsAsync().ConfigureAwait(false))
                    {
                        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{realmDb}\"; SELECT 1;").ConfigureAwait(false);
                        using var startup = new HNMO.Startup.Program();
                        var prepareMethod = typeof(HNMO.Startup.Program).GetMethod("PrepareRepositoryProviderAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                            ?? throw new MissingMethodException(nameof(HNMO.Startup.Program), "PrepareRepositoryProviderAsync");
                        var prepareTask = (Task<HNMO.Persistence.IMigratableDatabaseContextProvider>)prepareMethod.Invoke(
                            startup,
                            [false, false, initVersionId, NullLoggerFactory.Instance, new NullChangeListener()])!;
                        _ = await prepareTask.ConfigureAwait(false);
                    }

                    if (rollBackOneMigration)
                    {
                        using var migrationContext = new EntityDataContext();
                        var allMigrations = migrationContext.Database.GetMigrations().ToList();
                        Assert.That(allMigrations.Count, Is.GreaterThanOrEqualTo(2));
                        previousLastMigration = allMigrations[^1];
                        await migrationContext.GetService<IMigrator>().MigrateAsync(allMigrations[^2]).ConfigureAwait(false);
                        var appliedBefore = (await migrationContext.Database.GetAppliedMigrationsAsync().ConfigureAwait(false)).ToList();
                        Assert.That(appliedBefore, Does.Not.Contain(previousLastMigration));
                    }

                    await using var remapConn = new NpgsqlConnection(realmConn);
                    await remapConn.OpenAsync().ConfigureAwait(false);
                    await using (var updateCs = remapConn.CreateCommand())
                    {
                        updateCs.CommandText = """
                            UPDATE config."ConnectServerDefinition" SET "ClientListenerPort" = @classic WHERE "ServerId" = 0;
                            UPDATE config."ConnectServerDefinition" SET "ClientListenerPort" = @web WHERE "ServerId" <> 0;
                            UPDATE config."ChatServerEndpoint" SET "NetworkPort" = @chat;
                            """;
                        updateCs.Parameters.AddWithValue("classic", connectPortClassic);
                        updateCs.Parameters.AddWithValue("web", connectPortWeb);
                        updateCs.Parameters.AddWithValue("chat", chatPort);
                        await updateCs.ExecuteNonQueryAsync().ConfigureAwait(false);
                    }

                    var gsIds = new List<Guid>();
                    await using (var selectGs = remapConn.CreateCommand())
                    {
                        selectGs.CommandText = """SELECT "Id" FROM config."GameServerEndpoint" ORDER BY "Id";""";
                        await using var r = await selectGs.ExecuteReaderAsync().ConfigureAwait(false);
                        while (await r.ReadAsync().ConfigureAwait(false))
                        {
                            gsIds.Add(r.GetGuid(0));
                        }
                    }

                    foreach (var gsId in gsIds)
                    {
                        var freeGsPort = AllocateDistinctPort(reservedPorts, bridgeOffset);
                        await using var updateGs = remapConn.CreateCommand();
                        updateGs.CommandText = """UPDATE config."GameServerEndpoint" SET "NetworkPort" = @port WHERE "Id" = @id;""";
                        updateGs.Parameters.AddWithValue("port", freeGsPort);
                        updateGs.Parameters.AddWithValue("id", gsId);
                        await updateGs.ExecuteNonQueryAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    ResetStaticPersistenceRegistries();
                }
            }
        }

        var startupDll = Path.Combine(AppContext.BaseDirectory, "HNMO.Startup.dll");
        Assert.That(File.Exists(startupDll), $"HNMO.Startup.dll not found at {startupDll}");

        var shutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var startupArgs = emptyRealmDatabase
            ? new[] { startupDll, "-resolveIP:loopback", "--init-world" }
            : new[] { startupDll, "-resolveIP:loopback" };
        var psi = new ProcessStartInfo("dotnet", startupArgs)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment[HnmoSeasonInstance.EnvironmentVariableName] = seasonKey;
        psi.Environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
        psi.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{realmAdminPort}";
        psi.Environment["HNMO_SHUTDOWN_TOKEN"] = shutdownToken;
        psi.Environment["DB_HOST"] = builder.Host ?? "127.0.0.1";
        psi.Environment["DB_ADMIN_PW"] = builder.Password ?? TestPassword;
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        if (hostLoginFallback)
        {
            await ExecuteScalarAsync(
                this._maintenanceConnString,
                $"REVOKE ALL ON DATABASE \"{dbBase}\" FROM PUBLIC; REVOKE ALL ON DATABASE \"{realmDb}\" FROM PUBLIC; SELECT 1;").ConfigureAwait(false);
            psi.Environment[SeasonDatabaseLogins.SeasonUserVariableName] = builder.Username ?? "postgres";
            psi.Environment[SeasonDatabaseLogins.SeasonPasswordVariableName] = builder.Password ?? TestPassword;
            psi.Environment[SeasonDatabaseLogins.FallbackNoticeVariableName] = "1";
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start HNMO.Startup.dll");
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var deadline = DateTime.UtcNow.AddSeconds(emptyRealmDatabase ? 150 : 90);
            var opened = false;
            while (DateTime.UtcNow < deadline && !proc.HasExited)
            {
                if (emptyRealmDatabase || await IsPortOpenAsync(connectPortWeb).ConfigureAwait(false))
                {
                    try
                    {
                        using var resp = await http.GetAsync($"http://127.0.0.1:{realmAdminPort}/api/internal/endpoints").ConfigureAwait(false);
                        if (resp.IsSuccessStatusCode)
                        {
                            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            using var doc = JsonDocument.Parse(json);
                            if (doc.RootElement.TryGetProperty("realm", out var r)
                                && r.GetString() == seasonKey)
                            {
                                opened = true;
                                break;
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                await Task.Delay(500).ConfigureAwait(false);
            }

            if (opened && hostLoginFallback)
            {
                // Verify the realm does not die ~4s after initialization with 42501 on config/account/friend/guild.
                await Task.Delay(5_000).ConfigureAwait(false);
                Assert.That(proc.HasExited, Is.False, $"Realm exited unexpectedly after opening ports in host-login fallback mode. Err tail: {Tail(stderr)}");
                if (rollBackOneMigration && previousLastMigration is not null)
                {
                    await using var historyConnection = new NpgsqlConnection(realmConn);
                    await historyConnection.OpenAsync().ConfigureAwait(false);
                    await using var historyCommand = historyConnection.CreateCommand();
                    historyCommand.CommandText = """SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = @id;""";
                    historyCommand.Parameters.AddWithValue("id", previousLastMigration);
                    Assert.That(Convert.ToInt32(await historyCommand.ExecuteScalarAsync().ConfigureAwait(false)), Is.EqualTo(1), $"Expected pending migration {previousLastMigration} to be applied in fallback mode.");
                }
            }

            if (!opened)
            {
                Assert.Fail(
                    $"Secondary {seasonKey} process (S6Enabled={seasonSixEnabled}) failed to open connect port {connectPortWeb} / admin {realmAdminPort} within 90s. "
                    + $"HasExited={proc.HasExited}. Out tail: {Tail(stdout)}\nErr tail: {Tail(stderr)}");
            }
        }
        finally
        {
            if (!proc.HasExited)
            {
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{realmAdminPort}/api/internal/shutdown");
                    req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", shutdownToken);
                    using var _ = await http.SendAsync(req).ConfigureAwait(false);
                }
                catch
                {
                }

                if (!proc.WaitForExit(15_000))
                {
                    try
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(5000);
                    }
                    catch
                    {
                    }
                }
            }

            DeleteSeals(tempDir.FullName); // Also what the started server recorded for this folder.

            try
            {
                tempDir.Delete(recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Verifies that <c>HNMO.Startup --prepare-db</c> initializes database connection settings
    /// before preparing either Shared Host or Split Season 6.3 against real PostgreSQL.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PrepareDatabaseOnly_RealPostgresProcess_SucceedsForSharedHostAndSplitSeasonSixAsync()
    {
        var dbBase = "hnmo_prep_" + Guid.NewGuid().ToString("N")[..10];
        var s6Db = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonSix, dbBase, splitSeasonSix: true);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(s6Db);

        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbBase}\"; SELECT 1;").ConfigureAwait(false);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{s6Db}\"; SELECT 1;").ConfigureAwait(false);

        var tempDir = Directory.CreateTempSubdirectory("hnmo-prep-db-");
        try
        {
            var settingsPath = Path.Combine(tempDir.FullName, HostSettingsStore.FileName);
            var builder = new NpgsqlConnectionStringBuilder(this._baseConnString);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                DatabaseHost = builder.Host ?? "127.0.0.1",
                DatabasePort = builder.Port,
                DatabaseName = dbBase,
                DatabaseUser = builder.Username ?? "postgres",
                DatabasePassword = builder.Password ?? TestPassword,
                SeasonSixEnabled = true,
            });

            var startupDll = Path.Combine(AppContext.BaseDirectory, "HNMO.Startup.dll");
            Assert.That(File.Exists(startupDll), $"HNMO.Startup.dll not found at {startupDll}");

            async Task RunPrepareAsync(string extraArg, string seasonKey)
            {
                var psi = new ProcessStartInfo("dotnet", [startupDll, SeasonDatabaseLogins.PrepareDatabaseArgument, extraArg, "-resolveIP:loopback"])
                {
                    WorkingDirectory = AppContext.BaseDirectory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                psi.Environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
                psi.Environment[HnmoSeasonInstance.EnvironmentVariableName] = seasonKey;
                psi.Environment[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar] = "1";
                psi.Environment["DB_HOST"] = builder.Host ?? "127.0.0.1";
                psi.Environment["DB_ADMIN_USER"] = builder.Username ?? "postgres";
                psi.Environment["DB_ADMIN_PW"] = builder.Password ?? TestPassword;
                psi.Environment["HNMO_DEVELOPER_HUB"] = "off";

                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start HNMO.Startup.dll --prepare-db");
                var stdout = proc.StandardOutput.ReadToEndAsync();
                var stderr = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(120_000))
                {
                    try
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                    catch
                    {
                    }

                    Assert.Fail($"HNMO.Startup.dll --prepare-db timed out.\nSTDOUT:\n{await stdout.ConfigureAwait(false)}\nSTDERR:\n{await stderr.ConfigureAwait(false)}");
                }

                var outText = await stdout.ConfigureAwait(false);
                var errText = await stderr.ConfigureAwait(false);
                Assert.That(proc.ExitCode, Is.EqualTo(0), $"--prepare-db ({extraArg}, {seasonKey}) exited with {proc.ExitCode}.\nSTDOUT:\n{outText}\nSTDERR:\n{errText}");
            }

            await RunPrepareAsync("--mode:shared", HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);
            await RunPrepareAsync("--mode:allinone", HnmoSeasonInstance.SeasonSix).ConfigureAwait(false);

            var sharedLoginTableCount = await ExecuteScalarAsync(
                this.BuildDatabaseConnectionString(dbBase),
                "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'data' AND table_name = 'HnmoSeasonLogin';").ConfigureAwait(false);
            var s6AccountTableCount = await ExecuteScalarAsync(
                this.BuildDatabaseConnectionString(s6Db),
                "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'data' AND table_name = 'Account';").ConfigureAwait(false);
            Assert.That(sharedLoginTableCount, Is.EqualTo(1));
            Assert.That(s6AccountTableCount, Is.EqualTo(1));

            // Prepare scoped folder login for Shared Host, then launch Shared Host strictly under DB_SEASON_USER/DB_SEASON_PW.
            var oldKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
            var oldMachine = SeasonDatabaseLoginStore.MachineEntropyOverrideForTests;
            var oldForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
            bool scopedOk;
            string? scopedRole;
            string? scopedPassword;
            string? scopedReason;
            bool s6Ok;
            string? s6Role;
            string? s6Password;
            string? s6Reason;
            try
            {
                SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(tempDir.FullName, "unix-keys");
                SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "prep-db-test-machine";
                SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;
                var sharedOutcome = await HNMO.Persistence.EntityFramework.PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                    this.BuildDatabaseConnectionString(dbBase),
                    dbBase,
                    tempDir.FullName,
                    SeasonDatabaseLogins.SharedHostRoleFor(tempDir.FullName),
                    dbBase,
                    splitSeasonSix: true,
                    NullLogger.Instance,
                    CancellationToken.None).ConfigureAwait(false);
                scopedOk = sharedOutcome.UseScopedLogin;
                scopedRole = sharedOutcome.RoleName;
                scopedPassword = sharedOutcome.Password;
                scopedReason = sharedOutcome.FallbackReasonEn;

                var s6Outcome = await HNMO.Persistence.EntityFramework.PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                    this.BuildDatabaseConnectionString(dbBase),
                    dbBase,
                    tempDir.FullName,
                    SeasonDatabaseLogins.SeasonSixRoleFor(tempDir.FullName),
                    s6Db,
                    splitSeasonSix: true,
                    NullLogger.Instance,
                    CancellationToken.None).ConfigureAwait(false);
                s6Ok = s6Outcome.UseScopedLogin;
                s6Role = s6Outcome.RoleName;
                s6Password = s6Outcome.Password;
                s6Reason = s6Outcome.FallbackReasonEn;
            }
            finally
            {
                SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = oldKeyDir;
                SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = oldMachine;
                SeasonDatabaseLoginStore.ForceUnixFormatForTests = oldForceUnix;
            }

            Assert.That(scopedOk, Is.True, scopedReason);
            Assert.That(s6Ok, Is.True, s6Reason);

            var reservedPorts = new HashSet<int>();
            var sharedAdminPort = AllocateDistinctPort(reservedPorts, bridgeOffset: 0);
            var sharedShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            var sharedPsi = new ProcessStartInfo("dotnet", [startupDll, "--mode:shared", "-resolveIP:loopback"])
            {
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            sharedPsi.Environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
            sharedPsi.Environment[HnmoSeasonInstance.EnvironmentVariableName] = HnmoSeasonInstance.SeasonSix;
            sharedPsi.Environment[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar] = "1";
            sharedPsi.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{sharedAdminPort}";
            sharedPsi.Environment["HNMO_SHUTDOWN_TOKEN"] = sharedShutdownToken;
            sharedPsi.Environment["DB_HOST"] = builder.Host ?? "127.0.0.1";
            sharedPsi.Environment[SeasonDatabaseLogins.SeasonUserVariableName] = scopedRole!;
            sharedPsi.Environment[SeasonDatabaseLogins.SeasonPasswordVariableName] = scopedPassword!;
            sharedPsi.Environment["DB_ADMIN_USER"] = null;
            sharedPsi.Environment["DB_ADMIN_PW"] = null;
            sharedPsi.Environment["HNMO_DEVELOPER_HUB"] = "off";

            using var sharedProc = Process.Start(sharedPsi) ?? throw new InvalidOperationException("Failed to start HNMO.Startup.dll --mode:shared");
            var sharedOut = sharedProc.StandardOutput.ReadToEndAsync();
            var sharedErr = sharedProc.StandardError.ReadToEndAsync();
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                var deadline = DateTime.UtcNow.AddSeconds(60);
                var sharedReady = false;
                while (DateTime.UtcNow < deadline && !sharedProc.HasExited)
                {
                    try
                    {
                        using var resp = await http.GetAsync($"http://127.0.0.1:{sharedAdminPort}/api/internal/endpoints").ConfigureAwait(false);
                        if (resp.IsSuccessStatusCode)
                        {
                            sharedReady = true;
                            break;
                        }
                    }
                    catch
                    {
                    }

                    await Task.Delay(300).ConfigureAwait(false);
                }

                Assert.That(
                    sharedReady,
                    Is.True,
                    $"Shared Host failed to open admin port {sharedAdminPort} under scoped login '{scopedRole}' (HasExited={sharedProc.HasExited}).\nOUT:\n{Tail(sharedOut)}\nERR:\n{Tail(sharedErr)}");
            }
            finally
            {
                if (!sharedProc.HasExited)
                {
                    try
                    {
                        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{sharedAdminPort}/api/internal/shutdown");
                        req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", sharedShutdownToken);
                        using var _ = await http.SendAsync(req).ConfigureAwait(false);
                    }
                    catch
                    {
                    }

                    if (!sharedProc.WaitForExit(15_000))
                    {
                        try
                        {
                            sharedProc.Kill(entireProcessTree: true);
                            sharedProc.WaitForExit(5000);
                        }
                        catch
                        {
                        }
                    }
                }
            }

            // Also launch Split Season 6.3 strictly under hnmo_s6_<8hex> while dbBase contains config."GameConfiguration" without s6 SELECT rights.
            var s6AdminPort = AllocateDistinctPort(reservedPorts, bridgeOffset: 0);
            var s6ShutdownToken = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            var s6Psi = new ProcessStartInfo("dotnet", [startupDll, "--mode:allinone", "-resolveIP:loopback"])
            {
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            s6Psi.Environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
            s6Psi.Environment[HnmoSeasonInstance.EnvironmentVariableName] = HnmoSeasonInstance.SeasonSix;
            s6Psi.Environment[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar] = "1";
            s6Psi.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{s6AdminPort}";
            s6Psi.Environment["HNMO_SHUTDOWN_TOKEN"] = s6ShutdownToken;
            s6Psi.Environment["DB_HOST"] = builder.Host ?? "127.0.0.1";
            s6Psi.Environment[SeasonDatabaseLogins.SeasonUserVariableName] = s6Role!;
            s6Psi.Environment[SeasonDatabaseLogins.SeasonPasswordVariableName] = s6Password!;
            s6Psi.Environment["DB_ADMIN_USER"] = null;
            s6Psi.Environment["DB_ADMIN_PW"] = null;
            s6Psi.Environment["HNMO_DEVELOPER_HUB"] = "off";

            using var s6Proc = Process.Start(s6Psi) ?? throw new InvalidOperationException("Failed to start HNMO.Startup.dll --mode:allinone (s6)");
            var s6Out = s6Proc.StandardOutput.ReadToEndAsync();
            var s6Err = s6Proc.StandardError.ReadToEndAsync();
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                var deadline = DateTime.UtcNow.AddSeconds(120);
                var s6Ready = false;
                while (DateTime.UtcNow < deadline && !s6Proc.HasExited)
                {
                    try
                    {
                        using var resp = await http.GetAsync($"http://127.0.0.1:{s6AdminPort}/api/internal/endpoints").ConfigureAwait(false);
                        if (resp.IsSuccessStatusCode)
                        {
                            s6Ready = true;
                            break;
                        }
                    }
                    catch
                    {
                    }

                    await Task.Delay(300).ConfigureAwait(false);
                }

                Assert.That(
                    s6Ready,
                    Is.True,
                    $"Split Season 6.3 failed to open admin port {s6AdminPort} under scoped login '{s6Role}' (HasExited={s6Proc.HasExited}).\nOUT:\n{Tail(s6Out)}\nERR:\n{Tail(s6Err)}");
            }
            finally
            {
                if (!s6Proc.HasExited)
                {
                    try
                    {
                        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{s6AdminPort}/api/internal/shutdown");
                        req.Headers.TryAddWithoutValidation("X-HNMO-Shutdown-Token", s6ShutdownToken);
                        using var _ = await http.SendAsync(req).ConfigureAwait(false);
                    }
                    catch
                    {
                    }

                    if (!s6Proc.WaitForExit(15_000))
                    {
                        try
                        {
                            s6Proc.Kill(entireProcessTree: true);
                            s6Proc.WaitForExit(5000);
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            foreach (var dropDb in new[] { s6Db, dbBase })
            {
                try
                {
                    await ExecuteScalarAsync(
                        this._maintenanceConnString,
                        $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dropDb}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                    await ExecuteScalarAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{dropDb}\"; SELECT 1;").ConfigureAwait(false);
                    this._createdDatabases.Remove(dropDb);
                }
                catch
                {
                }
            }

            foreach (var role in SeasonDatabaseLogins.AllRolesFor(tempDir.FullName))
            {
                try
                {
                    await ExecuteScalarAsync(this._maintenanceConnString, $"DROP ROLE IF EXISTS \"{role}\"; SELECT 1;").ConfigureAwait(false);
                }
                catch
                {
                }
            }

            DeleteSeals(tempDir.FullName);
            try
            {
                tempDir.Delete(recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Verifies that under a non-owner <c>DB_SEASON_USER</c> login:
    /// <list type="bullet">
    /// <item><description><see cref="SplitSeasonSixMigrator.TryReadMarkerStatusAsync"/> reads <c>hnmo.hnmo_split_migration</c> without touching <c>config."GameConfiguration"</c>, and <see cref="SplitSeasonSixMigrator.MigrateIfNeededAsync"/> short-circuits on <c>completed</c>.</description></item>
    /// <item><description><see cref="PersistenceContextProvider.ReCreateDatabaseAsync(bool)"/> skips redundant <c>MigrateAsync</c> DDL when up to date (<c>dropExistingDatabase: false</c>) and refuses dropping (<c>dropExistingDatabase: true</c>).</description></item>
    /// </list>
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SplitSeasonSix_And_ReCreateDatabase_UnderScopedLogin_MatchesPolicyAsync()
    {
        var dbBase = "hnmo_pol_" + Guid.NewGuid().ToString("N")[..10];
        var s6Db = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonSix, dbBase, splitSeasonSix: true);
        this._createdDatabases.Add(dbBase);
        this._createdDatabases.Add(s6Db);

        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbBase}\"; SELECT 1;").ConfigureAwait(false);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{s6Db}\"; SELECT 1;").ConfigureAwait(false);

        var tempDir = Directory.CreateTempSubdirectory("hnmo-scoped-policy-");
        var prevUser = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName);
        var prevPw = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName);
        var oldKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
        var oldMachine = SeasonDatabaseLoginStore.MachineEntropyOverrideForTests;
        var oldForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
        try
        {
            var sharedOwnerConn = this.BuildDatabaseConnectionString(dbBase);
            var s6OwnerConn = this.BuildDatabaseConnectionString(s6Db);

            // Prepare both shared (hnmo with config."GameConfiguration") and s6 schemas using owner credentials.
            foreach (var targetConn in new[] { sharedOwnerConn, s6OwnerConn })
            {
                await using (var ef = new EntityDataContext { ConnectionStringOverride = targetConn })
                {
                    await ef.Database.MigrateAsync().ConfigureAwait(false);
                }

                await using (var admin = new HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext { ConnectionStringOverride = targetConn })
                {
                    await admin.Database.MigrateAsync().ConfigureAwait(false);
                    await HNMO.Persistence.EntityFramework.AdminAuth.AdminRbacMigration.EnsureReadyAndMigratedAsync(admin).ConfigureAwait(false);
                }

                await PostgresBootstrap.EnsureSharedSchemaAsync(targetConn).ConfigureAwait(false);
                await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(targetConn).ConfigureAwait(false);
            }

            // Seed config."GameConfiguration" in hnmo (not readable by hnmo_s6) and ledger marker rows.
            await using (var seed = new NpgsqlConnection(sharedOwnerConn))
            {
                await seed.OpenAsync().ConfigureAwait(false);
                await using var cmd = seed.CreateCommand();
                cmd.CommandText = SplitSeasonSixMigrator.LedgerSchemaSql + """
                    INSERT INTO hnmo.hnmo_split_migration (
                        migration_id, status, source_database, target_database,
                        source_last_migration, started_at_utc, completed_at_utc,
                        tables_copied, rows_copied, state_file_copied, updated_at_utc)
                    VALUES (@id, @status, @src, @dst, 'm1', now(), now(), 1, 1, false, now());
                    """;
                cmd.Parameters.AddWithValue("id", SplitSeasonSixMigrator.MigrationId);
                cmd.Parameters.AddWithValue("status", SplitSeasonSixMigrator.StatusCompleted);
                cmd.Parameters.AddWithValue("src", dbBase);
                cmd.Parameters.AddWithValue("dst", s6Db);
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(tempDir.FullName, "unix-keys");
            SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "scoped-policy-machine";
            SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;
            var s6Outcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                sharedOwnerConn,
                dbBase,
                tempDir.FullName,
                SeasonDatabaseLogins.SeasonSixRoleFor(tempDir.FullName),
                s6Db,
                splitSeasonSix: true,
                NullLogger.Instance,
                CancellationToken.None).ConfigureAwait(false);
            Assert.That(s6Outcome.UseScopedLogin, Is.True, s6Outcome.FallbackReasonEn);

            var scopedSharedConn = new NpgsqlConnectionStringBuilder(sharedOwnerConn)
            {
                Username = s6Outcome.RoleName,
                Password = s6Outcome.Password,
                Pooling = false,
            }.ConnectionString;
            var scopedS6Conn = new NpgsqlConnectionStringBuilder(s6OwnerConn)
            {
                Username = s6Outcome.RoleName,
                Password = s6Outcome.Password,
                Pooling = false,
            }.ConnectionString;

            // 1) TryReadMarkerStatusAsync and StatusCompleted short-circuit never query config."GameConfiguration".
            Assert.That(
                await SplitSeasonSixMigrator.TryReadMarkerStatusAsync(scopedSharedConn).ConfigureAwait(false),
                Is.EqualTo(SplitSeasonSixMigrator.StatusCompleted));
            var completedSkip = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(
                    SourceConnectionString: scopedSharedConn,
                    TargetConnectionString: scopedS6Conn,
                    SplitEnabled: true,
                    IsSeasonSixRealm: true)).ConfigureAwait(false);
            Assert.That(completedSkip.Outcome, Is.EqualTo(SplitMigrationOutcome.Skipped));
            Assert.That(completedSkip.SkipReason, Is.EqualTo(SplitSkipReason.AlreadyCompleted));

            // 2) ReCreateDatabaseAsync(false) succeeds without redundant MigrateAsync DDL when DB_SEASON_USER is set,
            //    while ReCreateDatabaseAsync(true) fails closed against dropping the DB.
            Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, s6Outcome.RoleName);
            Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, s6Outcome.Password);
            using var connScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(scopedS6Conn));
            PostgresBootstrap.ResetCacheForTests();
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, new NullChangeListener());
            using (var handle = await provider.ReCreateDatabaseAsync(dropExistingDatabase: false).ConfigureAwait(false))
            {
                Assert.That(handle, Is.Not.Null);
            }

            Assert.ThrowsAsync<InvalidOperationException>(() => provider.ReCreateDatabaseAsync(dropExistingDatabase: true));
        }
        finally
        {
            Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName, prevUser);
            Environment.SetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName, prevPw);
            SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = oldKeyDir;
            SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = oldMachine;
            SeasonDatabaseLoginStore.ForceUnixFormatForTests = oldForceUnix;
            NpgsqlConnection.ClearAllPools();
            foreach (var dropDb in new[] { s6Db, dbBase })
            {
                try
                {
                    await ExecuteScalarAsync(
                        this._maintenanceConnString,
                        $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dropDb}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                    await ExecuteScalarAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{dropDb}\"; SELECT 1;").ConfigureAwait(false);
                    this._createdDatabases.Remove(dropDb);
                }
                catch
                {
                }
            }

            foreach (var role in SeasonDatabaseLogins.AllRolesFor(tempDir.FullName))
            {
                try
                {
                    await ExecuteScalarAsync(this._maintenanceConnString, $"DROP ROLE IF EXISTS \"{role}\"; SELECT 1;").ConfigureAwait(false);
                }
                catch
                {
                }
            }

            DeleteSeals(tempDir.FullName);
            try
            {
                tempDir.Delete(recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>What is in the directories of the seal: names and permissions only, never the content.</summary>
    private static string DescribeSealDirectories()
        => string.Join(
            Environment.NewLine,
            UnixStatePathGuard.CandidateDirectories("/var/lib/hnmo/grandfather-seal", "grandfather-seal").Select(directory =>
            {
                try
                {
                    return Directory.Exists(directory)
                        ? $"{directory}: " + string.Join(", ", Directory.GetFiles(directory).Select(file => $"{Path.GetFileName(file)} {new FileInfo(file).Length} {(OperatingSystem.IsWindows() ? string.Empty : File.GetUnixFileMode(file).ToString())}"))
                        : $"{directory}: absent";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return $"{directory}: {ex.Message}";
                }
            }));

    /// <summary>Deletes the seal files of this test's own, unique save folder, whichever version and directory they are in.</summary>
    /// <param name="saveDirectory">The save folder of the test.</param>
    private static void DeleteSeals(string saveDirectory)
    {
        var folder = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? folder.ToLowerInvariant() : folder)))[..24];
        foreach (var directory in UnixStatePathGuard.CandidateDirectories("/var/lib/hnmo/grandfather-seal", "grandfather-seal").Where(Directory.Exists))
        {
            try
            {
                foreach (var file in Directory.GetFiles(directory, hash + ".*"))
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private string BuildDatabaseConnectionString(string databaseName)
    {
        var builder = new NpgsqlConnectionStringBuilder(this._baseConnString)
        {
            Database = databaseName,
            Pooling = false,
            CommandTimeout = 120,
        };
        return builder.ConnectionString;
    }

    private static string Tail(Task<string> streamTask)
    {
        if (!streamTask.IsCompletedSuccessfully)
        {
            return "(stream still open)";
        }

        var lines = streamTask.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join("\n", lines.TakeLast(60));
    }

    private static async Task<bool> IsPortOpenAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task<long> ExecuteScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static (int AdminBasePort, int RealmAdminPort) AllocateAdminPorts(
        string seasonKey,
        HashSet<int> reservedPorts,
        Func<int, bool>? isPortFree = null,
        int? startSeed = null)
    {
        const int rangeStart = 21000;
        const int rangeEnd = 29999;
        var check = isPortFree ?? IsLoopbackPortFree;
        var offset = HnmoSeasonInstance.AdminPortOffsetFor(seasonKey);
        var span = rangeEnd - rangeStart + 1;
        var seed = ((startSeed ?? Random.Shared.Next(span)) % span + span) % span;

        for (var i = 0; i < span; i++)
        {
            var adminBasePort = rangeStart + ((seed + i) % span);
            var realmAdminPort = adminBasePort + offset;
            if (realmAdminPort < rangeStart || realmAdminPort > rangeEnd)
            {
                continue;
            }

            if (reservedPorts.Contains(adminBasePort) || reservedPorts.Contains(realmAdminPort))
            {
                continue;
            }

            if (!check(realmAdminPort) || (adminBasePort != realmAdminPort && !check(adminBasePort)))
            {
                continue;
            }

            reservedPorts.Add(adminBasePort);
            reservedPorts.Add(realmAdminPort);
            return (adminBasePort, realmAdminPort);
        }

        throw new InvalidOperationException($"Could not find a free non-ephemeral admin port pair for season '{seasonKey}'.");
    }

    internal static int AllocateDistinctPort(
        HashSet<int> reservedPorts,
        int bridgeOffset,
        Func<int, bool>? isPortFree = null,
        int? startSeed = null)
    {
        const int rangeStart = 21000;
        const int rangeEnd = 29999;
        var check = isPortFree ?? IsLoopbackPortFree;
        var span = rangeEnd - rangeStart + 1;
        var seed = ((startSeed ?? Random.Shared.Next(span)) % span + span) % span;

        for (var i = 0; i < span; i++)
        {
            var port = rangeStart + ((seed + i) % span);
            if (reservedPorts.Contains(port))
            {
                continue;
            }

            var bridgePort = ProxyHeader.BridgePortFor(port, bridgeOffset);
            if (bridgeOffset != 0 && bridgePort is null)
            {
                continue;
            }

            if (bridgePort is { } bp && (bp == port || reservedPorts.Contains(bp)))
            {
                continue;
            }

            if (!check(port) || (bridgePort is { } bridgeToCheck && !check(bridgeToCheck)))
            {
                continue;
            }

            reservedPorts.Add(port);
            if (bridgePort is { } reservedBridge)
            {
                reservedPorts.Add(reservedBridge);
            }

            return port;
        }

        throw new InvalidOperationException("Could not find a free non-ephemeral loopback TCP port and bridge sibling.");
    }

    private static bool IsLoopbackPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static void RunTool(string bin, string tool, params string[] arguments)
    {
        var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}");
        if (!process.WaitForExit(300_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 300s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{tool} exited with {process.ExitCode}.");
        }
    }

    private sealed class NullChangeListener : IConfigurationChangeListener
    {
        public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent) => ValueTask.CompletedTask;

        public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation) => ValueTask.CompletedTask;

        public ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// N30: Verifies that Shared Host migration (<c>--mode:shared --prepare-db</c>) and
    /// <see cref="PostgresSharedAccountStore.EnsureSharedSchemaMigratedAsync"/> serialize on the same advisory lock
    /// when started concurrently against an empty database, without colliding on <c>CREATE SCHEMA</c> (<c>23505</c>).
    /// </summary>
    [Test]
    public async Task SharedHostAndEnsureSharedSchemaMigrated_ConcurrentExecution_DoNotCollideAsync()
    {
        var dbName = "hnmo_n30_" + Guid.NewGuid().ToString("N")[..10];
        this._createdDatabases.Add(dbName);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbName}\"; SELECT 1;").ConfigureAwait(false);

        var tempDir = Directory.CreateTempSubdirectory("hnmo-n30-");
        try
        {
            var settingsPath = Path.Combine(tempDir.FullName, HostSettingsStore.FileName);
            var builder = new NpgsqlConnectionStringBuilder(this._baseConnString);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                DatabaseHost = builder.Host ?? "127.0.0.1",
                DatabasePort = builder.Port,
                DatabaseName = dbName,
                DatabaseUser = builder.Username ?? "postgres",
                DatabasePassword = builder.Password ?? TestPassword,
                SeasonSixEnabled = true,
            });

            var startupDll = Path.Combine(AppContext.BaseDirectory, "HNMO.Startup.dll");
            Assert.That(File.Exists(startupDll), $"HNMO.Startup.dll not found at {startupDll}");

            var sharedConn = this.BuildDatabaseConnectionString(dbName);

            var psi = new ProcessStartInfo("dotnet", [startupDll, SeasonDatabaseLogins.PrepareDatabaseArgument, "--mode:shared", "-resolveIP:loopback"])
            {
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.Environment[HostSettingsStore.EnvironmentVariableName] = settingsPath;
            psi.Environment[HnmoSeasonInstance.EnvironmentVariableName] = HnmoSeasonInstance.SeasonSix;
            psi.Environment["DB_HOST"] = builder.Host ?? "127.0.0.1";
            psi.Environment["DB_ADMIN_USER"] = builder.Username ?? "postgres";
            psi.Environment["DB_ADMIN_PW"] = builder.Password ?? TestPassword;
            psi.Environment["HNMO_DEVELOPER_HUB"] = "off";

            var store = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance, isSeparateDatabase: true);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start HNMO.Startup.dll --mode:shared --prepare-db");
            var storeTask = store.EnsureSharedSchemaMigratedAsync(CancellationToken.None);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            var exitTask = Task.Run(() =>
            {
                if (!proc.WaitForExit(120_000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    Assert.Fail("HNMO.Startup.dll --mode:shared --prepare-db timed out.");
                }
            });

            await Task.WhenAll(storeTask, exitTask).ConfigureAwait(false);
            var outText = await stdoutTask.ConfigureAwait(false);
            var errText = await stderrTask.ConfigureAwait(false);
            Assert.That(proc.ExitCode, Is.EqualTo(0), $"--mode:shared --prepare-db exited with {proc.ExitCode}.\nSTDOUT:\n{outText}\nSTDERR:\n{errText}");
        }
        finally
        {
            try { tempDir.Delete(recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Verifies that <see cref="HNMO.Startup.Program.MigrateSharedHostDatabaseAsync"/> waits and retries
    /// on the owner path when PostgreSQL is still starting and answers only on the 3rd attempt.
    /// </summary>
    [Test]
    public async Task MigrateSharedHostDatabase_OwnerPath_WaitsWhenDatabaseAnswersOnThirdTryAsync()
    {
        var dbName = "hnmo_n30_wait_" + Guid.NewGuid().ToString("N")[..10];
        this._createdDatabases.Add(dbName);
        await ExecuteScalarAsync(this._maintenanceConnString, $"CREATE DATABASE \"{dbName}\"; SELECT 1;").ConfigureAwait(false);

        var sharedConn = this.BuildDatabaseConnectionString(dbName);
        using var connScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(sharedConn));
        PostgresBootstrap.ResetCacheForTests();

        var attempts = 0;
        var delays = new List<TimeSpan>();
        await HNMO.Startup.Program.MigrateSharedHostDatabaseAsync(
            sharedConn,
            hasProcessLoginOverride: false,
            NullLoggerFactory.Instance,
            CancellationToken.None,
            recoverOnceAsync: async (cs, lf, ct) =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new HNMO.Persistence.DatabaseCheckFailedException(
                        "PostgreSQL still starting",
                        new NpgsqlException("Connection refused"),
                        null);
                }

                await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(
                    cs,
                    NullLogger.Instance,
                    ct).ConfigureAwait(false);
            },
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }).ConfigureAwait(false);

        Assert.That(attempts, Is.EqualTo(3));
        Assert.That(delays, Has.Count.EqualTo(2));
        var tableCount = await ExecuteScalarAsync(
            sharedConn,
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'hnmo' AND table_name = 'player_feature_state';").ConfigureAwait(false);
        Assert.That(tableCount, Is.EqualTo(1));
    }

    private sealed class SingleDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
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

    private sealed class RoleAwareDatabaseSettingProvider(string baseConnectionString, string adminPassword) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
        {
            var (user, pw) = contextType.Name switch
            {
                nameof(ConfigurationContext) => ("config", "config"),
                nameof(AccountContext) or nameof(TradeContext) => ("account", "account"),
                nameof(FriendContext) => ("friend", "friend"),
                nameof(GuildContext) => ("guild", "guild"),
                _ => ("postgres", adminPassword),
            };
            var conn = new NpgsqlConnectionStringBuilder(baseConnectionString) { Username = user, Password = pw }.ConnectionString;
            return new() { ContextTypeName = contextType.FullName, ConnectionString = conn, DatabaseEngine = DatabaseEngine.Npgsql };
        }
    }
}
