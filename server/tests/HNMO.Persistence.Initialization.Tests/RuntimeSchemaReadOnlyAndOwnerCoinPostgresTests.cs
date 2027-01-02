// <copyright file="RuntimeSchemaReadOnlyAndOwnerCoinPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real PostgreSQL 16 verification for i379 PR 1:
/// runtime stores verify tables read-only with zero DDL or <c>42501</c> after owner bootstrap,
/// refuse missing tables before executing forbidden DDL, and two-phase coin recovery respects
/// <c>pg_prepared_xacts.owner</c> in both directions between old owner and per-season logins.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class RuntimeSchemaReadOnlyAndOwnerCoinPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "hnmo-i379-p1-test";

    private string? _tempPgFolder;
    private string? _pgBin;
    private string? _pgLogFile;
    private string? _baseConnectionString;

    /// <summary>Starts a disposable PostgreSQL cluster when <c>HNMO_TEST_POSTGRES_BIN</c> is set.</summary>
    [OneTimeSetUp]
    public void EnsurePostgresAvailable()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        if (!string.IsNullOrWhiteSpace(bin)
            && File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            this._pgBin = bin;
            this._tempPgFolder = Path.Combine(Path.GetTempPath(), $"hnmo-i379-p1-pg-{Guid.NewGuid():N}");
            var dataDir = Path.Combine(this._tempPgFolder, "data");
            Directory.CreateDirectory(this._tempPgFolder);

            var pwFile = Path.Combine(this._tempPgFolder, "pw.txt");
            File.WriteAllText(pwFile, TestPassword);
            RunPgTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");

            var port = AllocateFreePort();
            this._pgLogFile = Path.Combine(this._tempPgFolder, "postgres.log");
            var socketSetting = OperatingSystem.IsWindows() ? string.Empty : $" -c unix_socket_directories='{this._tempPgFolder}'";
            RunPgTool(
                bin,
                "pg_ctl",
                "start",
                "-D",
                dataDir,
                "-l",
                this._pgLogFile,
                "-o",
                $"-p {port} -c listen_addresses=127.0.0.1 -c max_prepared_transactions=64 -c log_statement=ddl{socketSetting}",
                "-w",
                "-t",
                "60");

            this._baseConnectionString = $"Host=127.0.0.1;Port={port};Username=postgres;Password={TestPassword};Database=postgres;Command Timeout=120;";
            return;
        }

        var configuredConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (!string.IsNullOrWhiteSpace(configuredConn))
        {
            this._baseConnectionString = configuredConn;
            return;
        }

        Assert.Ignore($"Set {PostgresBinEnv} or {PostgresConnEnv} to run real-PostgreSQL i379 PR 1 tests.");
    }

    /// <summary>Stops and deletes the disposable PostgreSQL cluster.</summary>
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

    /// <summary>
    /// After owner bootstrap, a low-privilege role without any <c>CREATE</c> rights runs every runtime store
    /// cleanly with zero DDL and zero <c>42501</c> permission errors in the PostgreSQL log.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Timeout(180_000)]
    public async Task RuntimeStores_NonOwnerRoleExecutesZeroDdlAndZero42501AfterOwnerBootstrapAsync()
    {
        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var dbName = $"hnmo_ro_{Guid.NewGuid():N}"[..24];
        var roleName = $"hnmo_rt_{Guid.NewGuid():N}"[..24];
        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        var ownerDbConn = WithDatabase(this._baseConnectionString!, dbName);

        var providerSetting = new SingleDbProvider(ownerDbConn);
        using (ConnectionConfigurator.UseTemporarily(providerSetting))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await PostgresBootstrap.EnsureSharedSchemaAsync(ownerDbConn).ConfigureAwait(false);
        }

        await ExecuteSqlAsync(
            ownerDbConn,
            $"""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{roleName}') THEN
                    CREATE ROLE "{roleName}" WITH LOGIN PASSWORD '{TestPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
                END IF;
            END
            $$;
            REVOKE CREATE ON SCHEMA public, hnmo, data, admin FROM PUBLIC;
            GRANT CONNECT ON DATABASE "{dbName}" TO "{roleName}";
            GRANT USAGE ON SCHEMA public, hnmo, data, admin, config, friend, guild TO "{roleName}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public, hnmo, data, admin TO "{roleName}";
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public, hnmo, data, admin TO "{roleName}";
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES ('11111111-1111-1111-1111-111111111111', 'roplayer', 'x', '', '', now(), 0, 0, false, false, false, false, '', 100, 0, 0)
            ON CONFLICT DO NOTHING;
            """).ConfigureAwait(false);

        var roleDbConn = WithRole(ownerDbConn, roleName, TestPassword);
        var logOffset = this.LogPosition();

        // Clear static cache so we force actual PostgreSQL verification with the restricted role.
        PostgresBootstrap.InvalidateSharedSchemaCache(roleDbConn);

        var giftStore = new PostgresGiftItemStore(roleDbConn);
        var serial = Guid.NewGuid();
        giftStore.Upsert(new GiftItemTag(serial, true, true, Guid.NewGuid(), "GiftBox", "host", "ro", DateTimeOffset.UtcNow));
        Assert.That(giftStore.TryGet(serial), Is.Not.Null);

        var logStore = new PostgresGmCommandLogStore(roleDbConn);
        logStore.Append(new GmCommandLogEntry(Guid.NewGuid(), DateTimeOffset.UtcNow, "host", "GM", "/make", "p1", "14 13", "ro", "Granted", null));
        Assert.That(logStore.ReadPage(0, 10).Total, Is.GreaterThanOrEqualTo(1));

        var auctionStore = new PostgresItemAuctionStore(roleDbConn);
        await auctionStore.EnsureSchemaAsync().ConfigureAwait(false);
        var createdAuction = await auctionStore.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "auc_" + Guid.NewGuid().ToString("N")[..8],
                SellerLogin = "roplayer",
                SellerCharacter = "RoChar",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 100,
                CreatedAtUtc = DateTime.UtcNow,
                EndsAtUtc = DateTime.UtcNow.AddMinutes(5),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 5).ConfigureAwait(false);
        Assert.That(createdAuction, Is.EqualTo(AuctionCreateStatus.Success));

        var ticketStore = new PostgresSharedLoginTicketStore(roleDbConn);
        await ticketStore.AddAsync("hash-" + Guid.NewGuid().ToString("N"), "roplayer", DateTimeOffset.UtcNow.AddMinutes(5)).ConfigureAwait(false);

        var given = await PostgresMissedWelcomeCoins.GiveOnceAsync(roleDbConn, 0, CashShopCoinType.WCoinC, "server", "test", []).ConfigureAwait(false);
        Assert.That(given, Is.EqualTo(0));

        var arena = new PostgresArenaShared(roleDbConn);
        Assert.That(arena.GetPoints("roplayer"), Is.Zero);

        var stateBackend = new PostgresHnmoPlayerStateRowBackend(roleDbConn);
        stateBackend.EnsureSchema();
        Assert.That(stateBackend.LoadAll("qol"), Is.Empty);

        PostgresDbLogRetentionStore.AppendChatLine(roleDbConn, DateTime.UtcNow, 0, "Lorencia", "RoChar", Guid.Parse("11111111-1111-1111-1111-111111111111"), 0, null, "hi");

        await PostgresBootstrap.EnsureSharedSchemaAsync(roleDbConn).ConfigureAwait(false);
        var sharedStore = new PostgresSharedAccountStore(roleDbConn, NullLoggerFactory.Instance, isSeparateDatabase: false);
        await sharedStore.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);

        using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(roleDbConn)))
        {
            var pcp = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            using var adminRepo = new AdminUserRepository(
                new SetupService(pcp, new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null)),
                NullLogger<AdminUserRepository>.Instance);
            Assert.That(await adminRepo.EnsureStorageAsync().ConfigureAwait(false), Is.True);
        }

        if (this._pgLogFile is not null)
        {
            var appended = this.ReadLogFrom(logOffset);
            Assert.Multiple(() =>
            {
                Assert.That(appended, Does.Not.Contain("42501"));
                Assert.That(appended, Does.Not.Contain("permission denied").IgnoreCase);
                Assert.That(appended, Does.Not.Contain("CREATE TABLE").IgnoreCase);
                Assert.That(appended, Does.Not.Contain("CREATE SCHEMA").IgnoreCase);
                Assert.That(appended, Does.Not.Contain("CREATE UNLOGGED TABLE").IgnoreCase);
                Assert.That(appended, Does.Not.Contain("CREATE INDEX").IgnoreCase);
                Assert.That(appended, Does.Not.Contain("ALTER TABLE").IgnoreCase);
            });
        }
    }

    /// <summary>
    /// On a blank database where tables do not exist yet, a login without <c>CREATE</c> rights refuses before sending DDL,
    /// leaving zero <c>permission denied</c> lines in the PostgreSQL log.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Timeout(180_000)]
    public async Task RuntimeStores_MissingTables_NonOwnerRefusesBeforeExecutingForbiddenDdlAsync()
    {
        var dbName = $"hnmo_miss_{Guid.NewGuid():N}"[..24];
        var roleName = $"hnmo_no_{Guid.NewGuid():N}"[..24];
        await this.CreateDatabaseAsync(dbName).ConfigureAwait(false);
        var ownerDbConn = WithDatabase(this._baseConnectionString!, dbName);

        await ExecuteSqlAsync(
            ownerDbConn,
            $"""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{roleName}') THEN
                    CREATE ROLE "{roleName}" WITH LOGIN PASSWORD '{TestPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
                END IF;
            END
            $$;
            REVOKE CREATE ON DATABASE "{dbName}" FROM PUBLIC;
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
            GRANT CONNECT ON DATABASE "{dbName}" TO "{roleName}";
            """).ConfigureAwait(false);

        var roleDbConn = WithRole(ownerDbConn, roleName, TestPassword);
        var logOffset = this.LogPosition();
        PostgresBootstrap.InvalidateSharedSchemaCache(roleDbConn);

        Assert.Multiple(() =>
        {
            Assert.Throws<InvalidOperationException>(() => new PostgresGiftItemStore(roleDbConn).TryGet(Guid.NewGuid()));
            Assert.Throws<InvalidOperationException>(() => new PostgresGmCommandLogStore(roleDbConn).ReadPage(0, 10));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await new PostgresItemAuctionStore(roleDbConn).EnsureSchemaAsync().ConfigureAwait(false));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await new PostgresSharedLoginTicketStore(roleDbConn).AddAsync("h", "a", DateTimeOffset.UtcNow.AddMinutes(1)).ConfigureAwait(false));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await PostgresMissedWelcomeCoins.GiveOnceAsync(roleDbConn, 0, CashShopCoinType.WCoinC, "s", "r", []).ConfigureAwait(false));
            Assert.Throws<InvalidOperationException>(() => new PostgresArenaShared(roleDbConn).GetPoints("a"));
            Assert.Throws<InvalidOperationException>(() => new PostgresHnmoPlayerStateRowBackend(roleDbConn).EnsureSchema());
            Assert.Throws<InvalidOperationException>(() => PostgresDbLogRetentionStore.EnsureSchema(roleDbConn));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await PostgresBootstrap.EnsureSharedSchemaAsync(roleDbConn).ConfigureAwait(false));
        });

        if (this._pgLogFile is not null)
        {
            var appended = this.ReadLogFrom(logOffset);
            Assert.Multiple(() =>
            {
                Assert.That(appended, Does.Not.Contain("42501"));
                Assert.That(appended, Does.Not.Contain("permission denied").IgnoreCase);
            });
        }
    }

    /// <summary>
    /// Simulates crashes between <c>PREPARE TRANSACTION</c> and <c>COMMIT PREPARED</c>:
    /// a non-superuser season login leaves owner-prepared transactions alone without <c>42501</c> until settled by the owner,
    /// and a season-prepared transaction is left alone by another season login until settled by its own login or owner.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Timeout(180_000)]
    public async Task CoinLeftovers_CrashBetweenPrepareAndCommit_OldLoginVsSeasonLogin_BothDirectionsAsync()
    {
        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var sharedDb = "hnmo";
        var s9Db = "hnmo_s9";
        var s9Role = $"hnmo_s9_{Guid.NewGuid():N}"[..24];
        var arenaRole = $"hnmo_ar_{Guid.NewGuid():N}"[..24];

        await this.RecreateDatabaseAsync(sharedDb).ConfigureAwait(false);
        await this.RecreateDatabaseAsync(s9Db).ConfigureAwait(false);

        var ownerShared = WithDatabase(this._baseConnectionString!, sharedDb);
        var ownerS9 = WithDatabase(this._baseConnectionString!, s9Db);

        using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(ownerShared)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await PostgresBootstrap.EnsureSharedSchemaAsync(ownerShared).ConfigureAwait(false);
        }

        using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(ownerS9)))
        {
            var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await PostgresBootstrap.EnsureSharedSchemaAsync(ownerS9).ConfigureAwait(false);
        }

        await ExecuteSqlAsync(
            ownerShared,
            $"""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{s9Role}') THEN
                    CREATE ROLE "{s9Role}" WITH LOGIN PASSWORD '{TestPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{arenaRole}') THEN
                    CREATE ROLE "{arenaRole}" WITH LOGIN PASSWORD '{TestPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
                END IF;
            END
            $$;
            GRANT CONNECT ON DATABASE "{sharedDb}" TO "{s9Role}", "{arenaRole}";
            GRANT USAGE ON SCHEMA public, hnmo, data TO "{s9Role}", "{arenaRole}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE data."Account", data."CashShopCoinGrant", hnmo.player_feature_state TO "{s9Role}", "{arenaRole}";
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES ('22222222-2222-2222-2222-222222222222', 'cointest', 'x', '', '', now(), 0, 0, false, false, false, false, '', 100, 0, 0)
            ON CONFLICT DO NOTHING;
            """).ConfigureAwait(false);

        await ExecuteSqlAsync(
            ownerS9,
            $"""
            GRANT CONNECT ON DATABASE "{s9Db}" TO "{s9Role}";
            GRANT USAGE ON SCHEMA data, hnmo, public TO "{s9Role}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA data, hnmo, public TO "{s9Role}";
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES ('22222222-2222-2222-2222-222222222222', 'cointest', 'x', '', '', now(), 0, 0, false, false, false, false, '', 100, 0, 0)
            ON CONFLICT DO NOTHING;
            """).ConfigureAwait(false);

        var s9SharedConn = WithRole(ownerShared, s9Role, TestPassword);
        var s9OwnConn = WithRole(ownerS9, s9Role, TestPassword);
        var arenaSharedConn = WithRole(ownerShared, arenaRole, TestPassword);

        var logOffset = this.LogPosition();

        // Direction 1: old owner login ('postgres') crashes between PREPARE TRANSACTION and COMMIT PREPARED.
        var ownerStore = new PostgresSharedAccountStore(ownerShared, NullLoggerFactory.Instance, isSeparateDatabase: true);
        var opOld = Guid.NewGuid();
        var gidOld = SharedCoinGid.Build("s9", opOld);
        var prepOld = await ownerStore.BeginPreparedCoinChangeAsync("cointest", new CoinBalances(-25, 0, 0), gidOld, SharedCoinGid.OperationLockKey(gidOld)).ConfigureAwait(false);
        Assert.That(prepOld, Is.Not.Null);
        await prepOld!.DisposeAsync().ConfigureAwait(false);
        await ExecuteSqlAsync(
            ownerS9,
            $"INSERT INTO data.\"AssetOperation\" (\"Id\", \"AccountId\", \"Kind\", \"PayloadHash\", \"PendingCount\", \"Source\", \"CreatedAt\") VALUES ('{opOld}', '22222222-2222-2222-2222-222222222222', 'shared-coin-spend', 'h', 0, 'game', now());").ConfigureAwait(false);

        // Starting as non-superuser season login must neither fail with 42501 nor attempt to settle postgres's xact.
        var s9Store = new PostgresSharedAccountStore(s9SharedConn, NullLoggerFactory.Instance, isSeparateDatabase: true);
        Assert.That(await s9Store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        var s9PassOverOld = await new SharedCoinLeftoverRecovery(s9SharedConn, "s9", s9OwnConn, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(s9PassOverOld.Skipped, Does.Contain(gidOld));
            Assert.That(s9PassOverOld.Committed, Is.Empty);
            Assert.That(s9PassOverOld.RolledBack, Is.Empty);
        });

        // Owner settles the old leftover before/after start -> balance drops from 100 to 75.
        var ownerPass = await new SharedCoinLeftoverRecovery(ownerShared, null, null, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
        Assert.That(ownerPass.Committed, Is.EqualTo(new[] { gidOld }));

        // Direction 2: season login ('hnmo_s9_rt') prepares two xacts (one with receipt, one without) and crashes.
        var opS9Commit = Guid.NewGuid();
        var gidS9Commit = SharedCoinGid.Build("s9", opS9Commit);
        var prepCommit = await s9Store.BeginPreparedCoinChangeAsync("cointest", new CoinBalances(-15, 0, 0), gidS9Commit, SharedCoinGid.OperationLockKey(gidS9Commit)).ConfigureAwait(false);
        Assert.That(prepCommit, Is.Not.Null);
        await prepCommit!.DisposeAsync().ConfigureAwait(false);
        await ExecuteSqlAsync(
            s9OwnConn,
            $"INSERT INTO data.\"AssetOperation\" (\"Id\", \"AccountId\", \"Kind\", \"PayloadHash\", \"PendingCount\", \"Source\", \"CreatedAt\") VALUES ('{opS9Commit}', '22222222-2222-2222-2222-222222222222', 'shared-coin-spend', 'h', 0, 'game', now());").ConfigureAwait(false);

        // Arena (another non-superuser login) cannot settle s9's prepared xact and does not hit 42501.
        var arenaPass = await new SharedCoinLeftoverRecovery(arenaSharedConn, null, null, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
        Assert.That(arenaPass.Skipped, Does.Contain(gidS9Commit));

        // While running lock is held, owner skips s9's prepared xact; s9 itself settles its own prepared xact.
        await using (var running = new SharedCoinRealmPresence(s9SharedConn, "s9"))
        {
            await running.EnsureHeldAsync(CancellationToken.None).ConfigureAwait(false);
            var ownerWhileRunning = await new SharedCoinLeftoverRecovery(ownerShared, null, null, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
            Assert.That(ownerWhileRunning.Skipped, Does.Contain(gidS9Commit));

            var s9OwnPass = await new SharedCoinLeftoverRecovery(s9SharedConn, "s9", s9OwnConn, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
            Assert.That(s9OwnPass.Committed, Is.EqualTo(new[] { gidS9Commit }));
        }

        // Now s9 prepares one without receipt and crashes completely; owner settles it cleanly via Rollback.
        var opS9Rollback = Guid.NewGuid();
        var gidS9Rollback = SharedCoinGid.Build("s9", opS9Rollback);
        var prepRollback = await s9Store.BeginPreparedCoinChangeAsync("cointest", new CoinBalances(-10, 0, 0), gidS9Rollback, SharedCoinGid.OperationLockKey(gidS9Rollback)).ConfigureAwait(false);
        Assert.That(prepRollback, Is.Not.Null);
        await prepRollback!.DisposeAsync().ConfigureAwait(false);

        var ownerRollbackPass = await new SharedCoinLeftoverRecovery(ownerShared, null, null, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
        for (var i = 0; i < 50 && ownerRollbackPass.Skipped.Count > 0; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            ownerRollbackPass = await new SharedCoinLeftoverRecovery(ownerShared, null, null, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
        }

        Assert.That(ownerRollbackPass.RolledBack, Is.EqualTo(new[] { gidS9Rollback }));
        var finalAccount = await ownerStore.FindAsync("cointest").ConfigureAwait(false);
        Assert.That(finalAccount?.Coins.WCoinC, Is.EqualTo(60));

        if (this._pgLogFile is not null)
        {
            var appended = this.ReadLogFrom(logOffset);
            Assert.Multiple(() =>
            {
                Assert.That(appended, Does.Not.Contain("42501"));
                Assert.That(appended, Does.Not.Contain("permission denied").IgnoreCase);
            });
        }
    }

    private static string WithDatabase(string connString, string database)
        => new NpgsqlConnectionStringBuilder(connString) { Database = database, Pooling = false }.ConnectionString;

    private static string WithRole(string connString, string username, string password)
        => new NpgsqlConnectionStringBuilder(connString) { Username = username, Password = password, Pooling = false }.ConnectionString;

    private static async Task ExecuteSqlAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void RunPgTool(string binDir, string toolName, params string[] arguments)
    {
        var exe = Path.Combine(binDir, OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exe}.");
        // Drain stdout/stderr concurrently with a bounded wait: on Windows, pg_ctl's background
        // postgres.exe grandchild can inherit redirected pipe handles and cause synchronous ReadToEnd()
        // to block indefinitely after pg_ctl itself exits.
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(60_000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException($"{toolName} did not exit within 60s.");
        }

        _ = Task.WhenAll(stdoutTask, stderrTask).Wait(5_000);
        var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
        var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"{toolName} exited with {proc.ExitCode}: {stdout}\n{stderr}");
        }
    }

    private long LogPosition() => this._pgLogFile is not null && File.Exists(this._pgLogFile) ? new FileInfo(this._pgLogFile).Length : 0L;

    private string ReadLogFrom(long offset)
    {
        if (this._pgLogFile is null || !File.Exists(this._pgLogFile))
        {
            return string.Empty;
        }

        using var stream = new FileStream(this._pgLogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (offset > stream.Length)
        {
            offset = 0;
        }

        stream.Seek(offset, SeekOrigin.Begin);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private async Task CreateDatabaseAsync(string databaseName)
    {
        await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{databaseName}\";").ConfigureAwait(false);
    }

    private async Task RecreateDatabaseAsync(string databaseName)
    {
        await ExecuteSqlAsync(
            this._baseConnectionString!,
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{databaseName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
        await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{databaseName}\";").ConfigureAwait(false);
        await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{databaseName}\";").ConfigureAwait(false);
    }

    private sealed class SingleDbProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Reload()
        {
        }

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName!, ConnectionString = connectionString };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName!, ConnectionString = connectionString };
    }
}
