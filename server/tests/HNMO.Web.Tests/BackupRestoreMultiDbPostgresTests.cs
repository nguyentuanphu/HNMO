// <copyright file="BackupRestoreMultiDbPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL integration tests for multi-database atomic restore and rollback (<c>hnmo</c> + <c>hnmo_classic</c>
/// + newly created DB cleanup + save-file rollback) discovered by the CI <c>server-tests</c> PostgreSQL job via
/// <c>HNMO_TEST_POSTGRES</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BackupRestoreMultiDbPostgresTests
{
    private string _host = "127.0.0.1";
    private int _port = 5432;
    private string _username = "postgres";
    private string _password = string.Empty;
    private string _psql = string.Empty;
    private string _pgDump = string.Empty;

    /// <summary>Resolves the disposable PostgreSQL server and CLI tools before running the multi-DB rollback tests.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn) || baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run the multi-DB backup restore rollback tests.");
        }

        var builder = new NpgsqlConnectionStringBuilder(baseConn);
        this._host = string.IsNullOrWhiteSpace(builder.Host) ? "127.0.0.1" : builder.Host;
        this._port = builder.Port > 0 ? builder.Port : 5432;
        this._username = string.IsNullOrWhiteSpace(builder.Username) ? "postgres" : builder.Username;
        this._password = builder.Password ?? string.Empty;
        var (binFolder, skipReason) = HNMO.Tests.PostgresToolLocator
            .FindProgramsAsync(baseConn, requirePsql: true)
            .GetAwaiter()
            .GetResult();
        if (binFolder is null)
        {
            HNMO.Tests.PostgresToolLocator.FailOnCiOrIgnore(skipReason);
        }

        var ext = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        this._psql = Path.Combine(binFolder!, "psql" + ext);
        this._pgDump = Path.Combine(binFolder!, "pg_dump" + ext);
    }

    /// <summary>
    /// Verifies that when a multi-DB restore creates a new DB, overwrites the 1st DB (<c>hnmo</c>) and live save files,
    /// and then fails on the 2nd DB (<c>hnmo_classic</c>), both pre-existing DBs and save files roll back identically
    /// and any newly created DB is dropped cleanly.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task FailedRestoreOnSecondDatabase_ClassicIncluded_RollsBackFirstDbAndSaveFilesAndDropsNewDbAsync()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "hnmo-web-pg-rollback-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(workDir, "save");
        Directory.CreateDirectory(saveDir);

        try
        {
            // Scenario A: hnmo + hnmo_classic exist pre-restore; hnmo_s9 does NOT exist.
            // Backup creates hnmo_s9, overwrites hnmo + save files, then fails on hnmo_classic (2nd existing DB).
            await this.RecreateCleanDatabasesAsync(["hnmo", "hnmo_classic"], dropOnly: ["hnmo_s9", "hnmo_arena", "classic"]).ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT, zen INT); INSERT INTO s6_state VALUES (1, 'LIVE_S6', 500);").ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo_classic", "CREATE TABLE classic_state (id INT PRIMARY KEY, hero TEXT, resets INT); INSERT INTO classic_state VALUES (1, 'LIVE_CLASSIC', 12);").ConfigureAwait(false);

            var liveMarker = Path.Combine(saveDir, "live-marker.txt");
            await File.WriteAllTextAsync(liveMarker, "BACKUP_SAVE_A").ConfigureAwait(false);
            var dumpA = Path.Combine(workDir, "bad-multi-a.sql");
            await File.WriteAllTextAsync(
                dumpA,
                """
                -- HNMO_DB_BEGIN hnmo_s9
                CREATE TABLE s9_temp (id INT PRIMARY KEY, note TEXT);
                INSERT INTO s9_temp VALUES (1, 'TEMP_NEW_DB');
                -- HNMO_DB_END hnmo_s9
                -- HNMO_DB_BEGIN hnmo
                CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT, zen INT);
                INSERT INTO s6_state VALUES (1, 'OVERWRITTEN_S6', 9999);
                -- HNMO_DB_END hnmo
                -- HNMO_DB_BEGIN hnmo_classic
                CREATE TABLE classic_state (id INT PRIMARY KEY, hero TEXT, resets INT);
                INSERT INTO classic_state VALUES (1, 'OVERWRITTEN_CLASSIC', 99);
                INSERT INTO nonexistent_table_force_second_db_failure VALUES (1);
                -- HNMO_DB_END hnmo_classic
                """).ConfigureAwait(false);

            var backupA = ControlOperations.CreateBackupZip(saveDir, dumpA, utcNow: new DateTimeOffset(2026, 12, 17, 6, 0, 0, TimeSpan.Zero));
            File.Delete(dumpA);
            await File.WriteAllTextAsync(liveMarker, "LIVE_SAVE_A").ConfigureAwait(false);

            var thrownA = await CatchExceptionAsync(() =>
                DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                    saveDir,
                    backupA.FileName,
                    InstallIdChoice.KeepThisFolder,
                    hasDatabaseSql: true,
                    this._psql,
                    this._pgDump,
                    ensureDatabaseRunningAsync: null,
                    this._port,
                    this._password,
                    restrictDirectory: null,
                    restrictFile: null,
                    onActiveRunChanged: null,
                    NullLogger.Instance,
                    CancellationToken.None,
                    this._host,
                    this._username)).ConfigureAwait(false);

            Assert.That(thrownA, Is.Not.Null, "Restore failing on 2nd DB must throw after atomic rollback");
            Assert.That(await File.ReadAllTextAsync(liveMarker).ConfigureAwait(false), Is.EqualTo("LIVE_SAVE_A"));
            Assert.That(await this.QueryScalarAsync("hnmo", "SELECT id || '|' || label || '|' || zen FROM s6_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_S6|500"));
            Assert.That(await this.QueryScalarAsync("hnmo_classic", "SELECT id || '|' || hero || '|' || resets FROM classic_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_CLASSIC|12"));
            Assert.That(await this.QueryScalarAsync("postgres", "SELECT COUNT(*) FROM pg_database WHERE datname = 'hnmo_s9';").ConfigureAwait(false), Is.EqualTo("0"));

            // Scenario B: hnmo + hnmo_s9 exist pre-restore; hnmo_classic does NOT exist.
            // Backup overwrites hnmo (1st DB) and creates + fails inside hnmo_classic (2nd DB).
            await this.RecreateCleanDatabasesAsync(["hnmo", "hnmo_s9"], dropOnly: ["hnmo_classic", "hnmo_arena", "classic"]).ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s6_state VALUES (1, 'LIVE_S6_B');").ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo_s9", "CREATE TABLE s9_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s9_state VALUES (1, 'LIVE_S9_B');").ConfigureAwait(false);

            await File.WriteAllTextAsync(liveMarker, "BACKUP_SAVE_B").ConfigureAwait(false);
            var dumpB = Path.Combine(workDir, "bad-multi-b.sql");
            await File.WriteAllTextAsync(
                dumpB,
                """
                -- HNMO_DB_BEGIN hnmo
                CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO s6_state VALUES (1, 'CORRUPT_S6_B');
                -- HNMO_DB_END hnmo
                -- HNMO_DB_BEGIN hnmo_classic
                CREATE TABLE classic_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO classic_state VALUES (1, 'CORRUPT_CLASSIC_B');
                INSERT INTO missing_classic_table_failure VALUES (1);
                -- HNMO_DB_END hnmo_classic
                """).ConfigureAwait(false);

            var backupB = ControlOperations.CreateBackupZip(saveDir, dumpB, utcNow: new DateTimeOffset(2026, 12, 17, 6, 5, 0, TimeSpan.Zero));
            File.Delete(dumpB);
            await File.WriteAllTextAsync(liveMarker, "LIVE_SAVE_B").ConfigureAwait(false);

            var thrownB = await CatchExceptionAsync(() =>
                DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                    saveDir,
                    backupB.FileName,
                    InstallIdChoice.KeepThisFolder,
                    hasDatabaseSql: true,
                    this._psql,
                    this._pgDump,
                    ensureDatabaseRunningAsync: null,
                    this._port,
                    this._password,
                    restrictDirectory: null,
                    restrictFile: null,
                    onActiveRunChanged: null,
                    NullLogger.Instance,
                    CancellationToken.None,
                    this._host,
                    this._username)).ConfigureAwait(false);

            Assert.That(thrownB, Is.Not.Null, "Restore failing on newly created hnmo_classic DB must throw");
            Assert.That(await File.ReadAllTextAsync(liveMarker).ConfigureAwait(false), Is.EqualTo("LIVE_SAVE_B"));
            Assert.That(await this.QueryScalarAsync("hnmo", "SELECT id || '|' || label FROM s6_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_S6_B"));
            Assert.That(await this.QueryScalarAsync("hnmo_s9", "SELECT id || '|' || label FROM s9_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_S9_B"));
            Assert.That(await this.QueryScalarAsync("postgres", "SELECT COUNT(*) FROM pg_database WHERE datname = 'hnmo_classic';").ConfigureAwait(false), Is.EqualTo("0"));
        }
        finally
        {
            await this.RecreateCleanDatabasesAsync([], dropOnly: ["hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic", "classic"]).ConfigureAwait(false);
            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The recovery snapshot is only removed when it isn't needed anymore. When the restore fails, or can't be recorded
    /// as completed, and the rollback fails as well, it stays and can still be used.
    /// </summary>
    /// <param name="recordingFails">Whether the restore works, but recording it as completed fails; otherwise, loading the database fails.</param>
    /// <param name="rollbackFails">Whether the database can't be put back in the rollback.</param>
    /// <returns>The async test task.</returns>
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public async Task FailedRestore_KeepsRecoverySnapshotUnlessRollbackWorkedAsync(bool recordingFails, bool rollbackFails)
    {
        // A template database can't be dropped, so the rollback can't put the old one in its place.
        const string BlockRollbackSql = "ALTER DATABASE hnmo IS_TEMPLATE true;";
        const string UnblockSql = "UPDATE pg_database SET datistemplate = false WHERE datname = 'hnmo';";
        const string LabelSql = "SELECT label FROM s6_state;";

        var workDir = Path.Combine(Path.GetTempPath(), "hnmo-web-pg-keep-snapshot-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(workDir, "save");
        Directory.CreateDirectory(saveDir);
        var previousKey = BackupCrypto.EnvKeyOverrideForTests;
        BackupCrypto.EnvKeyOverrideForTests = Convert.ToBase64String(RandomNumberGenerator.GetBytes(BackupCrypto.KeySizeBytes));
        try
        {
            await this.RecreateCleanDatabasesAsync(["hnmo"], dropOnly: ["hnmo_s9", "hnmo_arena", "hnmo_classic", "classic"]).ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s6_state VALUES (1, 'LIVE');").ConfigureAwait(false);

            var liveMarker = Path.Combine(saveDir, "live-marker.txt");
            await File.WriteAllTextAsync(liveMarker, "BACKUP").ConfigureAwait(false);
            var dump = Path.Combine(workDir, "dump.sql");
            await File.WriteAllTextAsync(
                dump,
                $"""
                -- HNMO_DB_BEGIN hnmo
                CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO s6_state VALUES (1, 'FROM_BACKUP');
                {(recordingFails ? string.Empty : "INSERT INTO missing_table VALUES (1);")}
                -- HNMO_DB_END hnmo

                """).ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dump, utcNow: new DateTimeOffset(2026, 12, 17, 6, 10, 0, TimeSpan.Zero));
            File.Delete(dump);
            await File.WriteAllTextAsync(liveMarker, "LIVE").ConfigureAwait(false);

            string? runDir = null;
            var manifestWrites = 0;
            var thrown = await CatchExceptionAsync(() =>
                DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                    saveDir,
                    backup.FileName,
                    InstallIdChoice.KeepThisFolder,
                    hasDatabaseSql: true,
                    this._psql,
                    this._pgDump,
                    ensureDatabaseRunningAsync: null,
                    this._port,
                    this._password,
                    restrictDirectory: null,
                    restrictFile: path =>
                    {
                        if (!Path.GetFileName(path).Contains("manifest", StringComparison.Ordinal))
                        {
                            return;
                        }

                        // The first one says that the restore is in progress, the second one that it's completed.
                        runDir = Path.GetDirectoryName(path);
                        manifestWrites++;
                        if (rollbackFails && manifestWrites == (recordingFails ? 2 : 1))
                        {
                            this.ExecSqlAsync("postgres", BlockRollbackSql).GetAwaiter().GetResult();
                        }

                        if (manifestWrites == 2 && recordingFails)
                        {
                            throw new IOException("No space left on device");
                        }
                    },
                    onActiveRunChanged: null,
                    NullLogger.Instance,
                    CancellationToken.None,
                    this._host,
                    this._username)).ConfigureAwait(false);

            Assert.That(thrown is AggregateException, Is.EqualTo(rollbackFails));
            Assert.That(await File.ReadAllTextAsync(liveMarker).ConfigureAwait(false), Is.EqualTo("LIVE"));

            // The next look at the snapshots also cleans up the ones which aren't needed anymore.
            var pending = ControlOperations.PruneAndListPendingRestoreSnapshots(saveDir);
            Assert.That(Directory.Exists(runDir), Is.EqualTo(rollbackFails));
            Assert.That(pending.Select(snapshot => snapshot.CanRollback), Is.EqualTo(rollbackFails ? new[] { true } : []));

            if (rollbackFails)
            {
                Assert.That(await this.QueryScalarAsync("hnmo", LabelSql).ConfigureAwait(false), Is.EqualTo(recordingFails ? "FROM_BACKUP" : "LIVE"));
                await this.ExecSqlAsync("postgres", UnblockSql).ConfigureAwait(false);
                await DatabaseRestoreCoordinator.RestoreSingleDatabaseFromCompressedFileAsync(
                    this._psql,
                    this._port,
                    this._password,
                    "hnmo",
                    Path.Combine(runDir!, "db", "hnmo.sql.gz"),
                    CancellationToken.None,
                    this._host,
                    this._username).ConfigureAwait(false);
            }

            Assert.That(await this.QueryScalarAsync("hnmo", LabelSql).ConfigureAwait(false), Is.EqualTo("LIVE"));
        }
        finally
        {
            BackupCrypto.EnvKeyOverrideForTests = previousKey;
            await this.ExecSqlAsync("postgres", UnblockSql).ConfigureAwait(false);
            await this.RecreateCleanDatabasesAsync([], dropOnly: ["hnmo"]).ConfigureAwait(false);
            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Verifies that an open prepared transaction in a season database (<c>hnmo_classic</c>) causes restore to refuse
    /// before anything is dropped or overwritten.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task OpenPreparedTransactionInSeasonDb_RefusesRestoreBeforeDroppingAnythingAsync()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "hnmo-web-pg-open-xact-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(workDir, "save");
        Directory.CreateDirectory(saveDir);
        const string Gid = "hnmo_test_open_classic_row56";

        try
        {
            await this.RecreateCleanDatabasesAsync(["hnmo", "hnmo_classic"], dropOnly: ["hnmo_s9", "hnmo_arena", "classic"]).ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s6_state VALUES (1, 'LIVE_S6');").ConfigureAwait(false);
            await this.ExecSqlAsync("hnmo_classic", "CREATE TABLE classic_state (id INT PRIMARY KEY, label TEXT); INSERT INTO classic_state VALUES (1, 'LIVE_CLASSIC');").ConfigureAwait(false);

            var liveMarker = Path.Combine(saveDir, "live-marker.txt");
            await File.WriteAllTextAsync(liveMarker, "BACKUP_SAVE").ConfigureAwait(false);
            var dump = Path.Combine(workDir, "valid-multi.sql");
            await File.WriteAllTextAsync(
                dump,
                """
                -- HNMO_DB_BEGIN hnmo
                CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO s6_state VALUES (1, 'FROM_BACKUP_S6');
                -- HNMO_DB_END hnmo
                -- HNMO_DB_BEGIN hnmo_classic
                CREATE TABLE classic_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO classic_state VALUES (1, 'FROM_BACKUP_CLASSIC');
                -- HNMO_DB_END hnmo_classic
                """).ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dump, utcNow: new DateTimeOffset(2026, 12, 17, 6, 20, 0, TimeSpan.Zero));
            File.Delete(dump);
            await File.WriteAllTextAsync(liveMarker, "LIVE_SAVE").ConfigureAwait(false);

            await this.ExecSqlAsync("hnmo_classic", $"BEGIN; UPDATE classic_state SET label = 'PENDING' WHERE id = 1; PREPARE TRANSACTION '{Gid}';").ConfigureAwait(false);

            var thrown = await CatchExceptionAsync(() =>
                DatabaseRestoreCoordinator.ExecuteBackupRestoreAfterStopAsync(
                    saveDir,
                    backup.FileName,
                    InstallIdChoice.KeepThisFolder,
                    hasDatabaseSql: true,
                    this._psql,
                    this._pgDump,
                    ensureDatabaseRunningAsync: null,
                    this._port,
                    this._password,
                    restrictDirectory: null,
                    restrictFile: null,
                    onActiveRunChanged: null,
                    NullLogger.Instance,
                    CancellationToken.None,
                    this._host,
                    this._username)).ConfigureAwait(false);

            Assert.That(thrown, Is.TypeOf<InvalidOperationException>());
            Assert.That(thrown!.Message, Does.Contain("hnmo_classic"));
            Assert.That(await File.ReadAllTextAsync(liveMarker).ConfigureAwait(false), Is.EqualTo("LIVE_SAVE"));
            Assert.That(await this.QueryScalarAsync("hnmo", "SELECT label FROM s6_state;").ConfigureAwait(false), Is.EqualTo("LIVE_S6"));
            Assert.That(await this.QueryScalarAsync("hnmo_classic", "SELECT label FROM classic_state;").ConfigureAwait(false), Is.EqualTo("LIVE_CLASSIC"));
        }
        finally
        {
            try
            {
                await this.ExecSqlAsync("hnmo_classic", $"ROLLBACK PREPARED '{Gid}';").ConfigureAwait(false);
            }
            catch
            {
            }

            await this.RecreateCleanDatabasesAsync([], dropOnly: ["hnmo", "hnmo_classic"]).ConfigureAwait(false);
            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="DatabaseRestoreCoordinator.SplitDatabaseDumpSections"/> accepts custom <c>baseDatabaseName</c>
    /// allowlists when passed explicitly.
    /// </summary>
    [Test]
    public void SplitDatabaseDumpSections_AcceptsCustomBaseDatabaseName()
    {
        const string Dump = """
            -- HNMO_DB_BEGIN myhost
            SELECT 1;
            -- HNMO_DB_END myhost
            -- HNMO_DB_BEGIN myhost_classic
            SELECT 2;
            -- HNMO_DB_END myhost_classic
            """;

        var sections = DatabaseRestoreCoordinator.SplitDatabaseDumpSections(Dump, baseDatabaseName: "myhost");
        Assert.That(sections?.Select(s => s.Database), Is.EqualTo(new[] { "myhost", "myhost_classic" }));
        Assert.Throws<InvalidDataException>(() => DatabaseRestoreCoordinator.SplitDatabaseDumpSections(Dump));
    }

    private static async Task<Exception?> CatchExceptionAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
            Assert.Fail("Expected database restore to fail and throw after rollback, but it returned normally.");
            return null;
        }
        catch (Exception ex) when (ex is not AssertionException)
        {
            return ex;
        }
    }

    private async Task RecreateCleanDatabasesAsync(IReadOnlyList<string> createList, IReadOnlyList<string> dropOnly)
    {
        foreach (var db in dropOnly.Concat(createList).Distinct(StringComparer.Ordinal))
        {
            await DatabaseRestoreCoordinator.DropDatabaseIfExistsAsync(
                this._psql,
                this._port,
                this._password,
                db,
                CancellationToken.None,
                this._host,
                this._username).ConfigureAwait(false);
        }

        foreach (var db in createList)
        {
            await DatabaseRestoreCoordinator.RunPsqlAsync(
                this._psql,
                this._port,
                this._password,
                "postgres",
                ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE \"{db}\";"],
                CancellationToken.None,
                this._host,
                this._username).ConfigureAwait(false);
        }
    }

    private Task ExecSqlAsync(string database, string sql) =>
        DatabaseRestoreCoordinator.RunPsqlAsync(
            this._psql,
            this._port,
            this._password,
            database,
            ["-v", "ON_ERROR_STOP=1", "-c", sql],
            CancellationToken.None,
            this._host,
            this._username);

    private async Task<string> QueryScalarAsync(string database, string sql)
    {
        var raw = await DatabaseRestoreCoordinator.RunPsqlAsync(
            this._psql,
            this._port,
            this._password,
            database,
            ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql],
            CancellationToken.None,
            this._host,
            this._username).ConfigureAwait(false);
        return raw.Trim();
    }
}
