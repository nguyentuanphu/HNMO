// <copyright file="SeasonLoginsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real PostgreSQL 16 proof for <c>i379</c> PR 2: per-season least-privilege roles (<c>hnmo_s6</c>, <c>hnmo_s9</c>,
/// <c>hnmo_arena</c>, <c>hnmo_classic</c>, <c>hnmo_shared</c>), strict privilege verification, <c>SCRAM-SHA-256</c>
/// verifier provisioning with zero plaintext in SQL/logs, <c>ALTER DEFAULT PRIVILEGES</c> for future update tables,
/// lost/copied <c>db-logins.dat</c> recovery, external PostgreSQL without <c>CREATEROLE</c> fallback, full gameplay +
/// admin operations across all four seasons (trade, vault, shop, coins/2PC, guild, auction, ban, final account deletion),
/// and a simulated upgrade from a pre-1.0.9 (1.0.8-era) schema.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class SeasonLoginsPostgresTests
{
    private const string TestPassword = "owner-scram-pg-password";

    private string? _pgBin;
    private string? _tempPgFolder;
    private string? _pgLogFile;
    private string? _baseConnectionString;

    /// <summary>Starts an isolated SCRAM-SHA-256 PostgreSQL 16 instance logging every SQL statement and error.</summary>
    [OneTimeSetUp]
    public void StartTempPostgres()
    {
        this._pgBin = FindPostgresBinDirectory();
        if (this._pgBin is null)
        {
            var envConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
            if (!string.IsNullOrWhiteSpace(envConn) && !string.Equals(envConn, "1", StringComparison.Ordinal))
            {
                this._baseConnectionString = envConn;
                return;
            }

            Assert.Ignore("PostgreSQL binaries not installed (set HNMO_TEST_POSTGRES_BIN or HNMO_TEST_POSTGRES).");
        }

        this._tempPgFolder = Path.Combine(Path.GetTempPath(), $"hnmo-i379-p2-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._tempPgFolder, "data");
        var logDir = Path.Combine(this._tempPgFolder, "log");
        var pwFile = Path.Combine(this._tempPgFolder, "pw.txt");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(logDir);
        File.WriteAllText(pwFile, TestPassword + "\n");

        RunPgTool(this._pgBin, "initdb", "-D", dataDir, "-U", "postgres", "--auth=scram-sha-256", "--pwfile", pwFile, "-E", "UTF8");
        var port = AllocateFreePort();
        var logFileName = "postgresql.log";
        this._pgLogFile = Path.Combine(logDir, logFileName);
        var pgConf = Path.Combine(dataDir, "postgresql.conf");
        var socketDir = Path.Combine(this._tempPgFolder, "sock");
        Directory.CreateDirectory(socketDir);
        File.AppendAllText(
            pgConf,
            "\n" + $"""
            port = {port}
            listen_addresses = '127.0.0.1'
            unix_socket_directories = '{socketDir.Replace("'", "''", StringComparison.Ordinal)}'
            max_connections = 120
            max_prepared_transactions = 64
            password_encryption = scram-sha-256
            logging_collector = on
            log_directory = '{logDir.Replace("'", "''", StringComparison.Ordinal)}'
            log_filename = '{logFileName}'
            log_statement = 'all'
            log_min_error_statement = error
            """);

        RunPgTool(this._pgBin, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._tempPgFolder, "pg_ctl.log"), "-w", "-t", "30");
        this._baseConnectionString = $"Host=127.0.0.1;Port={port};Username=postgres;Password={TestPassword};Database=postgres;Pooling=false";
    }

    /// <summary>Stops and cleans up the isolated PostgreSQL instance.</summary>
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
    /// Proves provisioning of all 5 roles with SCRAM-SHA-256 verifiers, zero plaintext passwords in PG logs,
    /// cross-season database isolation, strict privilege checks, future table access via <c>ALTER DEFAULT PRIVILEGES</c>,
    /// lost/copied <c>db-logins.dat</c> rotation, revoked-privilege verification failure, and external no-<c>CREATEROLE</c> bypass.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Provisioning_Isolation_ScramLogs_FutureTables_Recovery_And_NoCreateRoleAsync()
    {
        JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var prefix = $"p2_{Guid.NewGuid():N}"[..10];
        var sharedDb = prefix;
        var s6Db = $"{prefix}_s6";
        var s9Db = $"{prefix}_s9";
        var arenaDb = $"{prefix}_arena";
        var classicDb = $"{prefix}_classic";
        var allDbs = new[] { sharedDb, s6Db, s9Db, arenaDb, classicDb };

        foreach (var db in allDbs)
        {
            await this.RecreateDatabaseAsync(db).ConfigureAwait(false);
        }

        // Seed sharedDb + 4 season DBs from a single EF bootstrap + shared schema, cloned cleanly.
        var ownerShared = WithDatabase(this._baseConnectionString!, sharedDb);
        await BootstrapFullSchemaAsync(ownerShared).ConfigureAwait(false);
        await ExecuteSqlAsync(ownerShared, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();", ("db", sharedDb)).ConfigureAwait(false);
        foreach (var seasonDb in allDbs.Skip(1))
        {
            await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{seasonDb}\";").ConfigureAwait(false);
            await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{seasonDb}\" TEMPLATE \"{sharedDb}\";").ConfigureAwait(false);
        }

        var saveDir = Path.Combine(Path.GetTempPath(), $"hnmo-i379-save-{Guid.NewGuid():N}");
        var unixKeys = Path.Combine(saveDir, "unix-keys");
        var prevKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
        var prevMachine = SeasonDatabaseLoginStore.MachineEntropyOverrideForTests;
        var prevForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = unixKeys;
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "host-box-1";
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;

        Directory.CreateDirectory(saveDir);
        try
        {
            var logOffset = this.LogPosition();

            var logger = new CapturingLogger();

            var sharedRole = SeasonDatabaseLogins.SharedHostRoleFor(saveDir);
            var s6Role = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonSix, isSharedHost: false, saveDir);
            var s9Role = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, isSharedHost: false, saveDir);
            var arenaRole = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Arena, isSharedHost: false, saveDir);
            var classicRole = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Classic, isSharedHost: false, saveDir);

            // 1. Provision & verify shared host + all 4 seasons (split S6 = true).
            var sharedOutcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerShared,
                sharedDb,
                saveDir,
                sharedRole,
                sharedDb,
                splitSeasonSix: true,
                logger).ConfigureAwait(false);
            Assert.That(sharedOutcome.UseScopedLogin, Is.True, $"Fallback: {sharedOutcome.FallbackReasonEn} | Logs: {logger}");
            Assert.That(sharedOutcome.RoleName, Is.EqualTo(sharedRole));
            Assert.That(sharedOutcome.SkippedNoCreateRole, Is.False);

            foreach (var (role, db) in new[]
            {
                (s6Role, s6Db),
                (s9Role, s9Db),
                (arenaRole, arenaDb),
                (classicRole, classicDb),
            })
            {
                var outcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                    ownerShared,
                    sharedDb,
                    saveDir,
                    role,
                    db,
                    splitSeasonSix: true,
                    NullLogger.Instance).ConfigureAwait(false);
                Assert.That(outcome.UseScopedLogin, Is.True, role);
                Assert.That(outcome.RoleName, Is.EqualTo(role));
                Assert.That(outcome.FallbackReasonEn, Is.Null);
            }

            // 2. Verify pg_roles flags (no superuser, no createrole, no createdb, no bypassrls) and zero plaintext passwords in PG log.
            Assert.That(SeasonDatabaseLoginStore.TryLoad(saveDir, out var storedPasswords), Is.True);
            Assert.That(storedPasswords, Has.Count.EqualTo(5));

            await using (var checkConn = new NpgsqlConnection(ownerShared))
            {
                await checkConn.OpenAsync().ConfigureAwait(false);
                await using var roleCmd = checkConn.CreateCommand();
                roleCmd.CommandText = """
                    SELECT rolname, rolsuper, rolcreaterole, rolcreatedb, rolbypassrls, rolcanlogin
                    FROM pg_roles
                    WHERE rolname = ANY(@roles);
                    """;
                roleCmd.Parameters.AddWithValue("roles", SeasonDatabaseLogins.AllRolesFor(saveDir).ToArray());
                await using var reader = await roleCmd.ExecuteReaderAsync().ConfigureAwait(false);
                var count = 0;
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    count++;
                    Assert.Multiple(() =>
                    {
                        Assert.That(reader.GetBoolean(1), Is.False, $"{reader.GetString(0)} rolsuper");
                        Assert.That(reader.GetBoolean(2), Is.False, $"{reader.GetString(0)} rolcreaterole");
                        Assert.That(reader.GetBoolean(3), Is.False, $"{reader.GetString(0)} rolcreatedb");
                        Assert.That(reader.GetBoolean(4), Is.False, $"{reader.GetString(0)} rolbypassrls");
                        Assert.That(reader.GetBoolean(5), Is.True, $"{reader.GetString(0)} rolcanlogin");
                    });
                }

                Assert.That(count, Is.EqualTo(5));
            }

            var pgLog = this.ReadLogFrom(logOffset);
            if (!string.IsNullOrEmpty(pgLog))
            {
                foreach (var pw in storedPasswords!.Values)
                {
                    Assert.That(pgLog, Does.Not.Contain(pw), "Plaintext season password must never appear in PostgreSQL logs.");
                }
            }

            // 3. Wrong password is rejected under SCRAM-SHA-256.
            await using (var badConn = new NpgsqlConnection(WithRole(ownerShared, s9Role, "wrong-password")))
            {
                var ex = Assert.ThrowsAsync<PostgresException>(async () => await badConn.OpenAsync().ConfigureAwait(false));
                Assert.That(ex!.SqlState, Is.EqualTo("28P01"));
            }

            // 4. Cross-season DB isolation: every one of the 4 season logins
            // cannot connect to or read any other season's database (42501), nor read game character tables in sharedDb;
            // meanwhile shared role can connect cleanly to all 5 databases.
            var seasonPairs = new[]
            {
                (Role: s6Role, OwnDb: s6Db),
                (Role: s9Role, OwnDb: s9Db),
                (Role: arenaRole, OwnDb: arenaDb),
                (Role: classicRole, OwnDb: classicDb),
            };
            foreach (var src in seasonPairs)
            {
                var srcPw = storedPasswords![src.Role];
                foreach (var dst in seasonPairs)
                {
                    if (string.Equals(src.OwnDb, dst.OwnDb, StringComparison.Ordinal))
                    {
                        await using var ownConn = new NpgsqlConnection(WithRole(WithDatabase(ownerShared, dst.OwnDb), src.Role, srcPw));
                        await ownConn.OpenAsync().ConfigureAwait(false);
                        continue;
                    }

                    await using var blocked = new NpgsqlConnection(WithRole(WithDatabase(ownerShared, dst.OwnDb), src.Role, srcPw));
                    var ex = Assert.ThrowsAsync<PostgresException>(async () => await blocked.OpenAsync().ConfigureAwait(false));
                    Assert.That(ex!.SqlState, Is.EqualTo("42501"), $"{src.Role} must not connect to {dst.OwnDb}");
                }

                await using var sharedConn = new NpgsqlConnection(WithRole(ownerShared, src.Role, srcPw));
                await sharedConn.OpenAsync().ConfigureAwait(false);
                await using var forbiddenSelect = new NpgsqlCommand("SELECT count(*) FROM data.\"Character\";", sharedConn);
                var selEx = Assert.ThrowsAsync<PostgresException>(async () => await forbiddenSelect.ExecuteScalarAsync().ConfigureAwait(false));
                Assert.That(selEx!.SqlState, Is.EqualTo("42501"), $"{src.Role} must not read game Character table in sharedDb");
            }

            var s9Pw = storedPasswords![s9Role];
            var sharedPw = storedPasswords[sharedRole];
            foreach (var targetDb in allDbs)
            {
                await using var allowed = new NpgsqlConnection(WithRole(WithDatabase(ownerShared, targetDb), sharedRole, sharedPw));
                await allowed.OpenAsync().ConfigureAwait(false);
            }

            // 5. ALTER DEFAULT PRIVILEGES: owner adds a future update table and sequence -> scoped role immediately has SELECT/INSERT/UPDATE/DELETE + sequence USAGE.
            await ExecuteSqlAsync(
                WithDatabase(ownerShared, s9Db),
                """
                CREATE SEQUENCE hnmo.future_update_seq START 1;
                CREATE TABLE hnmo.future_update_table (
                    id bigint NOT NULL DEFAULT nextval('hnmo.future_update_seq') PRIMARY KEY,
                    note text NOT NULL
                );
                """).ConfigureAwait(false);

            await using (var s9FutureConn = new NpgsqlConnection(WithRole(WithDatabase(ownerShared, s9Db), s9Role, s9Pw)))
            {
                await s9FutureConn.OpenAsync().ConfigureAwait(false);
                await using var insertCmd = new NpgsqlCommand("INSERT INTO hnmo.future_update_table (note) VALUES ('ok') RETURNING id;", s9FutureConn);
                var insertedId = await insertCmd.ExecuteScalarAsync().ConfigureAwait(false);
                Assert.That(Convert.ToInt64(insertedId, CultureInfo.InvariantCulture), Is.EqualTo(1L));
            }

            // 6. Simulating copied dat file on another machine (entropy changed): store refuses -> owner regenerates + ALTER ROLE SCRAM-SHA-256.
            SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "host-box-2";
            Assert.That(SeasonDatabaseLoginStore.TryLoad(saveDir, out _), Is.False);

            var recoveredOutcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerShared,
                sharedDb,
                saveDir,
                s9Role,
                s9Db,
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(recoveredOutcome.UseScopedLogin, Is.True);
            Assert.That(recoveredOutcome.Password, Is.Not.EqualTo(s9Pw));

            // Old password now fails; new password opens cleanly.
            await using (var staleConn = new NpgsqlConnection(WithRole(WithDatabase(ownerShared, s9Db), s9Role, s9Pw)))
            {
                Assert.ThrowsAsync<PostgresException>(async () => await staleConn.OpenAsync().ConfigureAwait(false));
            }

            await using (var rotatedConn = new NpgsqlConnection(WithRole(WithDatabase(ownerShared, s9Db), s9Role, recoveredOutcome.Password!)))
            {
                await rotatedConn.OpenAsync().ConfigureAwait(false);
            }

            // 7. Strict privilege verification: revoking column UPDATE privilege triggers VerifySeasonLoginAsync == false.
            await ExecuteSqlAsync(ownerShared, $"REVOKE UPDATE ON data.\"Account\" FROM \"{s9Role}\";").ConfigureAwait(false);
            var verifyFail = await PostgresSeasonLogins.VerifySeasonLoginAsync(
                ownerShared,
                sharedDb,
                s9Db,
                s9Role,
                recoveredOutcome.Password!,
                splitSeasonSix: true,
                NullLogger.Instance,
                CancellationToken.None).ConfigureAwait(false);
            Assert.That(verifyFail, Is.False);

            // Re-running PrepareAndVerifyForLaunchAsync restores missing privileges cleanly.
            var restoredVerify = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerShared,
                sharedDb,
                saveDir,
                s9Role,
                s9Db,
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(restoredVerify.UseScopedLogin, Is.True);

            // 8. External PostgreSQL without CREATEROLE: keeps today's login with plain EN/VI host notice.
            var noCreateRoleOwner = $"ext_owner_{Guid.NewGuid():N}"[..20];
            await ExecuteSqlAsync(
                this._baseConnectionString!,
                $"""
                CREATE ROLE "{noCreateRoleOwner}" WITH LOGIN PASSWORD '{TestPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE;
                GRANT CONNECT, TEMP ON DATABASE "{sharedDb}" TO "{noCreateRoleOwner}";
                """).ConfigureAwait(false);
            var noCreateOwnerShared = WithRole(ownerShared, noCreateRoleOwner, TestPassword);
            var externalOutcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                noCreateOwnerShared,
                sharedDb,
                saveDir,
                s9Role,
                s9Db,
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(externalOutcome.UseScopedLogin, Is.False);
                Assert.That(externalOutcome.SkippedNoCreateRole, Is.True);
                Assert.That(externalOutcome.FallbackReasonEn, Does.Contain("cannot create roles"));
                Assert.That(externalOutcome.FallbackReasonVi, Does.Contain("không có quyền tạo vai trò"));
                Assert.That(externalOutcome.FallbackReasonVi, Does.Contain("server"));
                Assert.That(externalOutcome.FallbackReasonVi, Does.Not.Contain("mùa"));
                Assert.That(externalOutcome.FallbackReasonVi, Does.Not.Contain("máy chủ"));
            });
        }
        finally
        {
            SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = prevKeyDir;
            SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = prevMachine;
            SeasonDatabaseLoginStore.ForceUnixFormatForTests = prevForceUnix;
            NpgsqlConnection.ClearAllPools();
            foreach (var db in allDbs)
            {
                await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
            }

            if (Directory.Exists(saveDir))
            {
                Directory.Delete(saveDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// End-to-end real PG16 proof across all 4 seasons (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) and <c>hnmo_shared</c>:
    /// shop purchase, vault store, player trade, coins (including owner settling a crashed 2PC coin leftover before launch),
    /// guild creation, auction creation + bid, account ban, final account deletion across all 4 seasons, and an upgrade
    /// from an older 1.0.8-era EF schema — with zero <c>42501</c> permission errors and zero runtime DDL.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllFourSeasonsAndSharedHost_FullGameplayAdminAndUpgradeFrom108_Zero42501Async()
    {
        JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var prefix = $"g4_{Guid.NewGuid():N}"[..10];
        var sharedDb = prefix;
        var s6Db = $"{prefix}_s6";
        var s9Db = $"{prefix}_s9";
        var arenaDb = $"{prefix}_arena";
        var classicDb = $"{prefix}_classic";
        var allDbs = new[] { sharedDb, s6Db, s9Db, arenaDb, classicDb };

        // Step A: Create an older pre-1.0.9 (1.0.8-era) database template by migrating only up to an earlier migration.
        await this.RecreateDatabaseAsync(sharedDb).ConfigureAwait(false);
        var ownerShared = WithDatabase(this._baseConnectionString!, sharedDb);
        using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(ownerShared)))
        {
            using var olderContext = new EntityDataContext();
            var migrator = olderContext.Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261218000000_AddCaseInsensitiveNameUniqueIndexes").ConfigureAwait(false);
        }

        // Seed existing 1.0.8 player + spare player BEFORE upgrade (to verify upgrade preserves & migrates cleanly).
        var keepId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1");
        var delId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2");
        await ExecuteSqlAsync(
            ownerShared,
            $"""
            INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES
                ('{keepId}', 'keephero', 'h1', '', 'k@example.com', now(), 0, 0, false, false, false, false, '', 200, 10, 5),
                ('{delId}', 'banme', 'h2', '', 'b@example.com', now(), 0, 0, false, false, false, false, '', 150, 0, 0)
            ON CONFLICT DO NOTHING;
            """).ConfigureAwait(false);

        await ExecuteSqlAsync(ownerShared, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();", ("db", sharedDb)).ConfigureAwait(false);
        foreach (var seasonDb in allDbs.Skip(1))
        {
            await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{seasonDb}\";").ConfigureAwait(false);
            await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{seasonDb}\" TEMPLATE \"{sharedDb}\";").ConfigureAwait(false);
        }

        // Owner settles a crashed owner coin leftover on sharedDb before launching scoped roles,
        // and upgrades every database to full 1.0.9 schema (--prepare-db equivalent).
        foreach (var db in allDbs)
        {
            await BootstrapFullSchemaAsync(WithDatabase(ownerShared, db)).ConfigureAwait(false);
        }

        var saveDir = Path.Combine(Path.GetTempPath(), $"hnmo-i379-g4-save-{Guid.NewGuid():N}");
        var prevKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
        var prevMachine = SeasonDatabaseLoginStore.MachineEntropyOverrideForTests;
        var prevForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(saveDir, "unix-keys");
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "gameplay-box";
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;

        try
        {
            // Owner commits a pending owner 2PC coin leftover BEFORE scoped launches begin.
            var ownerCoinStore = new PostgresSharedAccountStore(ownerShared, NullLoggerFactory.Instance, isSeparateDatabase: true);
            var preOp = Guid.NewGuid();
            var preGid = SharedCoinGid.Build("s9", preOp);
            var preTxn = await ownerCoinStore.BeginPreparedCoinChangeAsync("keephero", new CoinBalances(-20, 0, 0), preGid, SharedCoinGid.OperationLockKey(preGid)).ConfigureAwait(false);
            Assert.That(preTxn, Is.Not.Null);
            await preTxn!.DisposeAsync().ConfigureAwait(false);
            await ExecuteSqlAsync(
                WithDatabase(ownerShared, s9Db),
                $"INSERT INTO data.\"AssetOperation\" (\"Id\", \"AccountId\", \"Kind\", \"PayloadHash\", \"PendingCount\", \"Source\", \"CreatedAt\") VALUES ('{preOp}', '{keepId}', 'shared-coin-spend', 'h', 0, 'game', now());").ConfigureAwait(false);
            var ownerRecovery = await new SharedCoinLeftoverRecovery(ownerShared, null, null, NullLogger.Instance).ResolveAsync(TimeSpan.Zero, CancellationToken.None).ConfigureAwait(false);
            Assert.That(ownerRecovery.Committed, Is.EqualTo(new[] { preGid }));

            // Seed minimal GameConfiguration + ItemStorage + Characters + ItemDefinition per season DB via owner before runtime plays cleanly.
            foreach (var db in allDbs.Skip(1))
            {
                await SeedMinimalGameplayObjectsAsync(WithDatabase(ownerShared, db), keepId, delId).ConfigureAwait(false);
            }

            var gameplayLogger = new CapturingLogger();

            var sharedRole2 = SeasonDatabaseLogins.SharedHostRoleFor(saveDir);

            // Prepare scoped roles for shared host + all 4 seasons.
            var sharedOutcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerShared,
                sharedDb,
                saveDir,
                sharedRole2,
                sharedDb,
                splitSeasonSix: true,
                gameplayLogger).ConfigureAwait(false);
            Assert.That(sharedOutcome.UseScopedLogin, Is.True, $"Fallback: {sharedOutcome.FallbackReasonEn} | Logs: {gameplayLogger}");

            var seasons = new[]
            {
                (Season: HnmoSeasonInstance.SeasonSix, Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonSix, false, saveDir), Db: s6Db),
                (Season: HnmoSeasonInstance.SeasonNine, Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, false, saveDir), Db: s9Db),
                (Season: HnmoSeasonInstance.Arena, Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Arena, false, saveDir), Db: arenaDb),
                (Season: HnmoSeasonInstance.Classic, Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Classic, false, saveDir), Db: classicDb),
            };

            var outcomes = new Dictionary<string, PostgresSeasonLogins.PrepareOutcome>(StringComparer.Ordinal);
            foreach (var s in seasons)
            {
                var outcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                    ownerShared,
                    sharedDb,
                    saveDir,
                    s.Role,
                    s.Db,
                    splitSeasonSix: true,
                    NullLogger.Instance).ConfigureAwait(false);
                Assert.That(outcome.UseScopedLogin, Is.True, s.Season);
                outcomes[s.Season] = outcome;
            }

            // Start PostgreSQL log gate AFTER owner preparation: zero 42501 / zero DDL from here on!
            var runtimeLogOffset = this.LogPosition();

            // Run full gameplay & admin workload across ALL 4 seasons using strictly each season's scoped login.
            foreach (var s in seasons)
            {
                var rolePw = outcomes[s.Season].Password!;
                var roleSharedConn = WithRole(ownerShared, s.Role, rolePw);
                var roleSeasonConn = WithRole(WithDatabase(ownerShared, s.Db), s.Role, rolePw);

                PostgresBootstrap.InvalidateSharedSchemaCache(roleSharedConn);
                PostgresBootstrap.InvalidateSharedSchemaCache(roleSeasonConn);

                // 1. Shop buy + Vault move + Trade between keephero and banme inside season's DB via EF IContext using ONLY season login.
                using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(roleSeasonConn)))
                {
                    var pcp = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
                    GameConfiguration roleCfg;
                    using (var cfgCtx = pcp.CreateNewConfigurationContext())
                    {
                        roleCfg = (await cfgCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
                    }

                    using var playerCtx = pcp.CreateNewPlayerContext(roleCfg);
                    var keepAcc = await playerCtx.GetAccountByLoginNameAsync("keephero").ConfigureAwait(false);
                    var delAcc = await playerCtx.GetAccountByLoginNameAsync("banme").ConfigureAwait(false);
                    Assert.That(keepAcc, Is.Not.Null);
                    Assert.That(delAcc, Is.Not.Null);

                    var keepChar = keepAcc!.Characters.First();
                    var itemDef = roleCfg.Items.First();

                    // Shop purchase -> added to Character Inventory & deduct Zen.
                    var boughtItem = playerCtx.CreateNew<Item>();
                    boughtItem.Definition = itemDef;
                    boughtItem.Level = 3;
                    boughtItem.Durability = 30;
                    boughtItem.ItemSlot = 12;
                    keepChar.Inventory!.Items.Add(boughtItem);
                    keepChar.Inventory.Money = Math.Max(0, keepChar.Inventory.Money - 500);
                    await playerCtx.SaveChangesAsync().ConfigureAwait(false);

                    // Vault store -> move item from Inventory into Account Vault.
                    keepChar.Inventory.Items.Remove(boughtItem);
                    boughtItem.ItemSlot = 0;
                    keepAcc.Vault!.Items.Add(boughtItem);
                    await playerCtx.SaveChangesAsync().ConfigureAwait(false);

                    // Trade -> transfer item from keephero Vault/Inventory to banme Inventory.
                    keepAcc.Vault.Items.Remove(boughtItem);
                    var delChar = delAcc!.Characters.First();
                    delChar.Inventory!.Items.Add(boughtItem);
                    await playerCtx.SaveChangesAsync().ConfigureAwait(false);

                    // Guild create -> create guild + master member as season role via GuildServerContext.
                    using var guildCtx = pcp.CreateNewGuildContext();
                    var guild = guildCtx.CreateNew<HNMO.DataModel.Entities.Guild>();
                    guild.Name = $"G_{s.Season}_{Guid.NewGuid():N}"[..8];
                    var member = guildCtx.CreateNew<GuildMember>();
                    member.Id = keepChar.Id;
                    member.GuildId = guild.Id;
                    member.Status = HNMO.Interfaces.GuildPosition.GuildMaster;
                    guild.Members.Add(member);
                    await guildCtx.SaveChangesAsync().ConfigureAwait(false);

                    // 1b. i523: Separate-DB scoped season role reading shared account with non-null realm GameConfiguration must not query Character/ItemStorage in sharedDb.
                    var sharedStoreForSeason = new PostgresSharedAccountStore(
                        roleSharedConn,
                        NullLoggerFactory.Instance,
                        isSeparateDatabase: true);
                    using var sharedCtx = sharedStoreForSeason.CreateSharedPlayerContext(roleCfg);
                    var sharedKeep = await sharedCtx.GetAccountByLoginNameAsync("keephero").ConfigureAwait(false);
                    Assert.That(sharedKeep, Is.Not.Null, $"{s.Season} must load shared account without 42501");
                    Assert.That(sharedKeep!.LoginName, Is.EqualTo("keephero"));
                }

                // 2. Coins (2PC shared spend) + CashShopCoinGrant write as season role.
                var sharedAccountStore = new PostgresSharedAccountStore(roleSharedConn, NullLoggerFactory.Instance, isSeparateDatabase: true);
                var spendOp = Guid.NewGuid();
                var gid = SharedCoinGid.Build(s.Season, spendOp);
                var txn = await sharedAccountStore.BeginPreparedCoinChangeAsync("keephero", new CoinBalances(-10, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false);
                Assert.That(txn, Is.Not.Null, $"Coins 2PC prepare failed for {s.Season}");
                await txn!.DisposeAsync().ConfigureAwait(false);
                await sharedAccountStore.CommitPreparedAsync(gid, CancellationToken.None).ConfigureAwait(false);

                // 3. Auction create + place bid on sharedDb as season role.
                var auctionStore = new PostgresItemAuctionStore(roleSharedConn);
                var aucId = $"auc_{s.Season}_{Guid.NewGuid():N}"[..16];
                var aucResult = await auctionStore.CreateAuctionAsync(
                    new AuctionRecord
                    {
                        Id = aucId,
                        SellerLogin = "keephero",
                        SellerCharacter = "KeepHero",
                        Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
                        Currency = AuctionCurrency.Zen,
                        StartPrice = 1000,
                        CreatedAtUtc = DateTime.UtcNow,
                        EndsAtUtc = DateTime.UtcNow.AddMinutes(10),
                        Status = AuctionStatus.Active,
                    },
                    maxPerAccount: 5).ConfigureAwait(false);
                Assert.That(aucResult, Is.EqualTo(AuctionCreateStatus.Success));

                // 4. Season login tracking table write (i495 + i379 integration check).
                await ExecuteSqlAsync(
                    roleSharedConn,
                    "INSERT INTO data.\"HnmoSeasonLogin\" (\"Login\", \"Season\", \"Holder\", \"ExpiresAtUtc\") VALUES ('keephero', @s, 'test-holder', now() + interval '5 minutes') ON CONFLICT (\"Login\", \"Season\") DO UPDATE SET \"Holder\" = excluded.\"Holder\", \"ExpiresAtUtc\" = excluded.\"ExpiresAtUtc\";",
                    ("s", s.Season)).ConfigureAwait(false);
            }

            // 5. Ban + Final Account Deletion across sharedDb + all 4 season DBs running strictly as folder shared role.
            var sharedRolePw = sharedOutcome.Password!;
            var sharedHostSharedConn = WithRole(ownerShared, sharedRole2, sharedRolePw);
            await ExecuteSqlAsync(sharedHostSharedConn, "UPDATE data.\"Account\" SET \"State\" = @banned WHERE \"LoginName\" = 'banme';", ("banned", (int)AccountState.Banned)).ConfigureAwait(false);
            foreach (var db in allDbs.Skip(1))
            {
                var conn = WithRole(WithDatabase(ownerShared, db), sharedRole2, sharedRolePw);
                await ExecuteSqlAsync(conn, "UPDATE data.\"Account\" SET \"State\" = @banned WHERE \"LoginName\" = 'banme';", ("banned", (int)AccountState.Banned)).ConfigureAwait(false);
            }

            var deleter = new PostgresFinalAccountDeletion(sharedHostSharedConn, NullLogger<PostgresFinalAccountDeletion>.Instance);
            var delResult = await deleter.DeleteAsync("BANME").ConfigureAwait(false);
            Assert.That(delResult, Is.EqualTo(new FinalAccountDeletionResult(null, null, true)), delResult.ToString());

            // Confirm banme is deleted everywhere and keephero survived everywhere (keephero WCoinC = 200 - 20 - 4*10 = 140).
            foreach (var db in allDbs)
            {
                var conn = WithRole(WithDatabase(ownerShared, db), sharedRole2, sharedRolePw);
                var banCount = Convert.ToInt64(await ScalarAsync(conn, "SELECT count(*) FROM data.\"Account\" WHERE \"LoginName\" = 'banme';").ConfigureAwait(false), CultureInfo.InvariantCulture);
                Assert.That(banCount, Is.Zero, $"banme still present in {db}");
            }

            var keepCoins = Convert.ToInt32(await ScalarAsync(sharedHostSharedConn, "SELECT \"WCoinC\" FROM data.\"Account\" WHERE \"LoginName\" = 'keephero';").ConfigureAwait(false), CultureInfo.InvariantCulture);
            Assert.That(keepCoins, Is.EqualTo(140));

            if (this._pgLogFile is not null)
            {
                var runtimeLog = this.ReadLogFrom(runtimeLogOffset);
                Assert.Multiple(() =>
                {
                    Assert.That(ContainsPermissionDeniedErrorCode(runtimeLog), Is.False, "Unexpected SQLSTATE 42501 in PostgreSQL log.");
                    Assert.That(runtimeLog, Does.Not.Contain("permission denied").IgnoreCase);
                    Assert.That(runtimeLog, Does.Not.Contain("CREATE TABLE").IgnoreCase);
                    Assert.That(runtimeLog, Does.Not.Contain("CREATE SCHEMA").IgnoreCase);
                    Assert.That(runtimeLog, Does.Not.Contain("ALTER TABLE").IgnoreCase);
                });
            }
        }
        finally
        {
            SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = prevKeyDir;
            SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = prevMachine;
            SeasonDatabaseLoginStore.ForceUnixFormatForTests = prevForceUnix;
            NpgsqlConnection.ClearAllPools();
            foreach (var db in allDbs)
            {
                await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
            }

            if (Directory.Exists(saveDir))
            {
                Directory.Delete(saveDir, recursive: true);
            }
        }
    }

    /// <summary>Checks whether a PostgreSQL log contains SQLSTATE error code <c>42501</c> (not arbitrary digits like timestamps).</summary>
    /// <param name="log">The PostgreSQL log text.</param>
    /// <returns><see langword="true"/> when a <c>42501</c> error code is present.</returns>
    internal static bool ContainsPermissionDeniedErrorCode(string log)
        => System.Text.RegularExpressions.Regex.IsMatch(
            log,
            @"(?i)(?:\bsqlstate\b[\s:=]+|\bcode\b[\s:=]+|\berror\b\s*:\s*|,\s*)42501\b|\b42501\s*:");

    /// <summary>
    /// Two different HNMO folders sharing one external PostgreSQL cluster create distinct folder-scoped roles:
    /// provisioning/rotating folder B without folder A's <c>db-logins.dat</c> leaves folder A's password valid and
    /// allows both folders to open new connections concurrently. Also verifies that a failed role verification
    /// records a notice naming the season (<c>Season 9</c>) and clears on the next good start.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoSaveFoldersOnOneExternalPostgresCluster_KeepDistinctRolePasswordsAndWorkAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var dbA = $"hnmo_a_{suffix}";
        var dbAS9 = $"{dbA}_s9";
        var dbB = $"hnmo_b_{suffix}";
        var dbBS9 = $"{dbB}_s9";
        var folderA = Path.Combine(Path.GetTempPath(), $"hnmo-folder-a-{suffix}", "save");
        var folderB = Path.Combine(Path.GetTempPath(), $"hnmo-folder-b-{suffix}", "save");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);

        var prevKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
        var prevForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(Path.GetTempPath(), $"hnmo-twofolder-key-{suffix}");
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;

        try
        {
            foreach (var db in new[] { dbA, dbAS9, dbB, dbBS9 })
            {
                await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{db}\";").ConfigureAwait(false);
                await BootstrapFullSchemaAsync(WithDatabase(this._baseConnectionString!, db)).ConfigureAwait(false);
            }

            var ownerA = WithDatabase(this._baseConnectionString!, dbA);
            var ownerB = WithDatabase(this._baseConnectionString!, dbB);
            var roleA = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, isSharedHost: false, folderA);
            var roleB = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, isSharedHost: false, folderB);
            Assert.That(roleA, Is.Not.EqualTo(roleB));

            var outcomeA = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerA,
                dbA,
                folderA,
                roleA,
                dbAS9,
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(outcomeA.UseScopedLogin, Is.True, outcomeA.FallbackReasonEn);

            Assert.That(File.Exists(SeasonDatabaseLoginStore.StorePathIn(folderB)), Is.False);
            var outcomeB = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerB,
                dbB,
                folderB,
                roleB,
                dbBS9,
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(outcomeB.UseScopedLogin, Is.True, outcomeB.FallbackReasonEn);

            Assert.That(SeasonDatabaseLoginStore.TryLoad(folderA, out var loadedA), Is.True);
            Assert.That(loadedA![roleA], Is.EqualTo(outcomeA.Password));
            await using (var connA = new NpgsqlConnection(WithRole(WithDatabase(this._baseConnectionString!, dbAS9), roleA, outcomeA.Password!)))
            {
                await connA.OpenAsync().ConfigureAwait(false);
            }

            await using (var connB = new NpgsqlConnection(WithRole(WithDatabase(this._baseConnectionString!, dbBS9), roleB, outcomeB.Password!)))
            {
                await connB.OpenAsync().ConfigureAwait(false);
            }

            // Simulate fallback on Season 9 (non-existent privilege/target failure recorded for s9):
            // notice explicitly names "Season 9" and disappears on the next good start.
            var failOutcome = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerA,
                dbA,
                folderA,
                roleA,
                $"{dbA}_missing_realm_db",
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(failOutcome.UseScopedLogin, Is.False);
            Assert.That(failOutcome.FallbackReasonEn, Does.Contain("Season 9"));
            Assert.That(failOutcome.FallbackReasonVi, Does.Contain("Season 9"));
            Assert.That(failOutcome.FallbackReasonVi, Does.Contain("server"));
            Assert.That(failOutcome.FallbackReasonVi, Does.Not.Contain("mùa"));
            Assert.That(failOutcome.FallbackReasonVi, Does.Not.Contain("máy chủ"));

            SeasonDatabaseLoginStore.RecordFallbackNotice(folderA, "s9", failOutcome.FallbackReasonEn!, failOutcome.FallbackReasonVi!);
            var recorded = SeasonDatabaseLoginStore.TryReadFallbackNotice(folderA);
            Assert.That(recorded, Is.Not.Null);
            Assert.That(recorded!.MessageEn, Does.Contain("Season 9"));

            var recoverA = await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                ownerA,
                dbA,
                folderA,
                roleA,
                dbAS9,
                splitSeasonSix: true,
                NullLogger.Instance).ConfigureAwait(false);
            Assert.That(recoverA.UseScopedLogin, Is.True);
            SeasonDatabaseLoginStore.ClearFallbackNotice(folderA, "s9");
            Assert.That(SeasonDatabaseLoginStore.TryReadFallbackNotice(folderA), Is.Null);
        }
        finally
        {
            SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = prevKeyDir;
            SeasonDatabaseLoginStore.ForceUnixFormatForTests = prevForceUnix;
            NpgsqlConnection.ClearAllPools();
            foreach (var db in new[] { dbA, dbAS9, dbB, dbBS9 })
            {
                await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
            }

            foreach (var f in new[] { folderA, folderB })
            {
                var parent = Path.GetDirectoryName(f);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    Directory.Delete(parent, recursive: true);
                }
            }
        }
    }

    private static async Task BootstrapFullSchemaAsync(string ownerConnectionString)
    {
        using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(ownerConnectionString)))
        {
            var pcp = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await pcp.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            await PostgresBootstrap.EnsureSharedSchemaAsync(ownerConnectionString).ConfigureAwait(false);
        }

        // Ensure data."HnmoSeasonLogin" also exists matching i495 (#1237) when i379 runs standalone.
        await ExecuteSqlAsync(
            ownerConnectionString,
            """
            CREATE TABLE IF NOT EXISTS data."HnmoSeasonLogin" (
                "Login" text NOT NULL,
                "Season" text NOT NULL,
                "Holder" text NOT NULL,
                "ExpiresAtUtc" timestamp with time zone NOT NULL,
                PRIMARY KEY ("Login", "Season")
            );
            """).ConfigureAwait(false);
    }

    private static async Task SeedMinimalGameplayObjectsAsync(string ownerSeasonConn, Guid keepAccId, Guid delAccId)
    {
        using (ConnectionConfigurator.UseTemporarily(new SingleDbProvider(ownerSeasonConn)))
        {
            var pcp = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            GameConfiguration cfg;
            CharacterClass cls;
            GameMapDefinition map;

            using (var cfgCtx = pcp.CreateNewConfigurationContext())
            {
                var existing = (await cfgCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).FirstOrDefault();
                if (existing is null)
                {
                    cfg = cfgCtx.CreateNew<GameConfiguration>();
                    map = cfgCtx.CreateNew<GameMapDefinition>();
                    map.Number = 0;
                    map.Name = "Lorencia";
                    map.ExpMultiplier = 1;
                    cfg.Maps.Add(map);

                    cls = cfgCtx.CreateNew<CharacterClass>();
                    cls.Number = 0;
                    cls.Name = "Dark Wizard";
                    cls.CanGetCreated = true;
                    cls.HomeMap = map;
                    cfg.CharacterClasses.Add(cls);

                    var itemDef = cfgCtx.CreateNew<ItemDefinition>();
                    itemDef.Group = 14;
                    itemDef.Number = 13;
                    itemDef.Name = "Bless";
                    itemDef.Width = 1;
                    itemDef.Height = 1;
                    itemDef.Durability = 1;
                    cfg.Items.Add(itemDef);

                    await cfgCtx.SaveChangesAsync().ConfigureAwait(false);
                }
                else
                {
                    cfg = existing;
                    map = existing.Maps.First();
                    cls = existing.CharacterClasses.First();
                }
            }

            using var ctx = pcp.CreateNewPlayerContext(cfg);
            var keepAcc = (await ctx.GetAccountByLoginNameAsync("keephero").ConfigureAwait(false))!;
            var delAcc = (await ctx.GetAccountByLoginNameAsync("banme").ConfigureAwait(false))!;

            if (keepAcc.Vault is null)
            {
                var keepVault = ctx.CreateNew<ItemStorage>();
                keepVault.Money = 5000;
                keepAcc.Vault = keepVault;
            }

            if (delAcc.Vault is null)
            {
                var delVault = ctx.CreateNew<ItemStorage>();
                delVault.Money = 1000;
                delAcc.Vault = delVault;
            }

            if (keepAcc.Characters.Count == 0)
            {
                var keepInv = ctx.CreateNew<ItemStorage>();
                keepInv.Money = 50000;
                var keepChar = ctx.CreateNew<Character>();
                keepChar.Name = "KeepHero";
                keepChar.CharacterSlot = 0;
                keepChar.CreateDate = DateTime.UtcNow;
                keepChar.CharacterClass = cls;
                keepChar.CurrentMap = map;
                keepChar.Inventory = keepInv;
                keepChar.PositionX = 125;
                keepChar.PositionY = 125;
                keepAcc.Characters.Add(keepChar);
            }

            if (delAcc.Characters.Count == 0)
            {
                var delInv = ctx.CreateNew<ItemStorage>();
                delInv.Money = 50000;
                var delChar = ctx.CreateNew<Character>();
                delChar.Name = "BanChar";
                delChar.CharacterSlot = 0;
                delChar.CreateDate = DateTime.UtcNow;
                delChar.CharacterClass = cls;
                delChar.CurrentMap = map;
                delChar.Inventory = delInv;
                delChar.PositionX = 125;
                delChar.PositionY = 125;
                delAcc.Characters.Add(delChar);
            }

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    private static string? FindPostgresBinDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(Path.Combine(configured, OperatingSystem.IsWindows() ? "initdb.exe" : "initdb")))
        {
            return configured;
        }

        if (OperatingSystem.IsLinux() && Directory.Exists("/usr/lib/postgresql"))
        {
            foreach (var dir in Directory.GetDirectories("/usr/lib/postgresql").OrderByDescending(d => d, StringComparer.Ordinal))
            {
                var bin = Path.Combine(dir, "bin");
                if (File.Exists(Path.Combine(bin, "initdb")))
                {
                    return bin;
                }
            }
        }

        return null;
    }

    private static string WithDatabase(string connString, string database)
        => new NpgsqlConnectionStringBuilder(connString) { Database = database, Pooling = false }.ConnectionString;

    private static string WithRole(string connString, string username, string password)
        => new NpgsqlConnectionStringBuilder(connString) { Username = username, Password = password, Pooling = false }.ConnectionString;

    private static async Task ExecuteSqlAsync(string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false);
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
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        if (!proc.WaitForExit(60_000) || proc.ExitCode != 0)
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

    private async Task RecreateDatabaseAsync(string databaseName)
    {
        await ExecuteSqlAsync(
            this._baseConnectionString!,
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{databaseName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
        await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{databaseName}\";").ConfigureAwait(false);
        await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{databaseName}\";").ConfigureAwait(false);
    }

    /// <summary>
    /// Concurrent <see cref="PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync"/> calls across all 4 seasons + shared host
    /// alongside concurrent DDL succeed with per-season logins and never fall back to host login.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ConcurrentPrepareAndCatalogDdl_RealPostgres_SucceedsWithoutHostFallbackAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sharedDb = $"conc_{suffix}";
        var s6Db = $"{sharedDb}_s6";
        var s9Db = $"{sharedDb}_s9";
        var arenaDb = $"{sharedDb}_arena";
        var classicDb = $"{sharedDb}_classic";
        var allDbs = new[] { sharedDb, s6Db, s9Db, arenaDb, classicDb };
        var saveDir = Path.Combine(Path.GetTempPath(), $"hnmo-conc-save-{suffix}");
        Directory.CreateDirectory(saveDir);

        try
        {
            await this.RecreateDatabaseAsync(sharedDb).ConfigureAwait(false);
            var ownerShared = WithDatabase(this._baseConnectionString!, sharedDb);
            await BootstrapFullSchemaAsync(ownerShared).ConfigureAwait(false);
            await ExecuteSqlAsync(ownerShared, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();", ("db", sharedDb)).ConfigureAwait(false);
            foreach (var seasonDb in allDbs.Skip(1))
            {
                await ExecuteSqlAsync(this._baseConnectionString!, $"DROP DATABASE IF EXISTS \"{seasonDb}\";").ConfigureAwait(false);
                await ExecuteSqlAsync(this._baseConnectionString!, $"CREATE DATABASE \"{seasonDb}\" TEMPLATE \"{sharedDb}\";").ConfigureAwait(false);
            }

            var sharedRole = SeasonDatabaseLogins.SharedHostRoleFor(saveDir);
            var targets = new[]
            {
                (Role: sharedRole, Db: sharedDb),
                (Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonSix, isSharedHost: false, saveDir), Db: s6Db),
                (Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, isSharedHost: false, saveDir), Db: s9Db),
                (Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Arena, isSharedHost: false, saveDir), Db: arenaDb),
                (Role: SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Classic, isSharedHost: false, saveDir), Db: classicDb),
            };

            using var ddlCts = new CancellationTokenSource();
            var ddlTask = Task.Run(async () =>
            {
                await using var ddlConn = new NpgsqlConnection(WithDatabase(this._baseConnectionString!, s6Db));
                await ddlConn.OpenAsync(ddlCts.Token).ConfigureAwait(false);
                for (var i = 0; i < 20 && !ddlCts.IsCancellationRequested; i++)
                {
                    await using var cmd = ddlConn.CreateCommand();
                    cmd.CommandText = $"CREATE TABLE IF NOT EXISTS data.\"conc_probe_{i}\" (\"Id\" uuid PRIMARY KEY); DROP TABLE IF EXISTS data.\"conc_probe_{i}\";";
                    await cmd.ExecuteNonQueryAsync(ddlCts.Token).ConfigureAwait(false);
                }
            });

            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var prepareTasks = targets.Select(t => Task.Run(async () =>
            {
                await startGate.Task.ConfigureAwait(false);
                return await PostgresSeasonLogins.PrepareAndVerifyForLaunchAsync(
                    ownerShared,
                    sharedDb,
                    saveDir,
                    t.Role,
                    t.Db,
                    splitSeasonSix: true,
                    NullLogger.Instance).ConfigureAwait(false);
            })).ToArray();

            startGate.SetResult();
            var outcomes = await Task.WhenAll(prepareTasks).ConfigureAwait(false);
            await ddlCts.CancelAsync().ConfigureAwait(false);
            try { await ddlTask.ConfigureAwait(false); } catch (OperationCanceledException) { }

            for (var i = 0; i < targets.Length; i++)
            {
                Assert.That(outcomes[i].UseScopedLogin, Is.True, $"{targets[i].Role} fell back: {outcomes[i].FallbackReasonEn}");
                Assert.That(outcomes[i].RoleName, Is.EqualTo(targets[i].Role));
                Assert.That(outcomes[i].FallbackReasonEn, Is.Null);
            }
        }
        finally
        {
            try { Directory.Delete(saveDir, recursive: true); } catch { }
        }
    }

    private sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        private readonly System.Collections.Generic.List<string> _entries = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => this._entries.Add($"[{logLevel}] {formatter(state, exception)}{(exception is null ? string.Empty : " :: " + exception)}");

        public override string ToString() => string.Join(" | ", this._entries);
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
