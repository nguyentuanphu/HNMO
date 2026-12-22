// <copyright file="BackupRestoreMultiDbRealPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Real PostgreSQL 16 integration tests for multi-database backup &amp; atomic rollback (<c>hnmo</c> + <c>hnmo_classic</c> + newly created DBs + live save files).
/// Gated on <c>HNMO_TEST_POSTGRES_BIN</c> (dir containing <c>initdb</c>, <c>pg_ctl</c>, <c>pg_dump</c>, <c>psql</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BackupRestoreMultiDbRealPostgresTests
{
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    private const string TestPassword = "launcher-test";

    [Test]
    public async Task FailedRestoreOnSecondDatabase_ClassicDbIncluded_RollsBackFirstDbSaveFilesAndDropsNewlyCreatedDbAsync()
    {
        var bin = PostgresBin();

        // Scenario A: Pre-existing hnmo + hnmo_classic DBs and live save file. Backup creates new DB (hnmo_s9), mutates 1st DB (hnmo),
        // overwrites save file, and FAILS on 2nd pre-existing DB (hnmo_classic). All changes must roll back and hnmo_s9 must be dropped.
        var folderA = NewFolder("a");
        try
        {
            var launcher = NewLauncher(folderA, bin, out var port);
            var saveDir = Path.Combine(folderA, "save");
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            await ExecSqlAsync(bin, port, "postgres", "CREATE DATABASE \"hnmo_classic\";").ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT, zen INT); INSERT INTO s6_state VALUES (1, 'LIVE_S6', 500);").ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo_classic", "CREATE TABLE classic_state (id INT PRIMARY KEY, hero TEXT, resets INT); INSERT INTO classic_state VALUES (1, 'LIVE_CLASSIC', 12);").ConfigureAwait(false);

            var liveMarker = Path.Combine(saveDir, "live-marker.txt");
            await File.WriteAllTextAsync(liveMarker, "LIVE_SAVE").ConfigureAwait(false);

            var dumpPath = Path.Combine(folderA, "bad-multi.sql");
            var badMultiSql = """
                -- HNMO_DB_BEGIN hnmo_s9
                CREATE TABLE s9_temp (id INT PRIMARY KEY, note TEXT);
                INSERT INTO s9_temp VALUES (1, 'SHOULD_BE_DROPPED');
                -- HNMO_DB_END hnmo_s9
                -- HNMO_DB_BEGIN hnmo
                CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT, zen INT);
                INSERT INTO s6_state VALUES (1, 'BACKUP_CORRUPT_S6', 9999);
                -- HNMO_DB_END hnmo
                -- HNMO_DB_BEGIN hnmo_classic
                CREATE TABLE classic_state (id INT PRIMARY KEY, hero TEXT, resets INT);
                INSERT INTO classic_state VALUES (1, 'BACKUP_CLASSIC', 99);
                SELECT * FROM this_table_does_not_exist_force_second_db_failure;
                -- HNMO_DB_END hnmo_classic
                """;
            await File.WriteAllTextAsync(dumpPath, badMultiSql).ConfigureAwait(false);

            // Pack backup zip with modified save file, then restore live save file BEFORE executing restore.
            await File.WriteAllTextAsync(liveMarker, "BACKUP_SAVE").ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dumpPath, utcNow: new DateTimeOffset(2026, 12, 17, 5, 0, 0, TimeSpan.Zero));
            File.Delete(dumpPath);
            await File.WriteAllTextAsync(liveMarker, "LIVE_SAVE").ConfigureAwait(false);

            var thrown = await CatchRestoreExceptionAsync(() =>
                launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true)).ConfigureAwait(false);
            Assert.That(thrown, Is.Not.Null, "Restore failing on 2nd DB must abort and throw after rolling back");

            Assert.That(await File.ReadAllTextAsync(liveMarker).ConfigureAwait(false), Is.EqualTo("LIVE_SAVE"), "Save file must roll back to pre-restore content");
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT id || '|' || label || '|' || zen FROM s6_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_S6|500"), "1st DB rows must be rolled back to exact pre-restore state");
            Assert.That(await QueryScalarAsync(bin, port, "hnmo_classic", "SELECT id || '|' || hero || '|' || resets FROM classic_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_CLASSIC|12"), "2nd DB (_classic) rows must be rolled back to exact pre-restore state");
            Assert.That(await QueryScalarAsync(bin, port, "postgres", "SELECT COUNT(*) FROM pg_database WHERE datname = 'hnmo_s9';").ConfigureAwait(false), Is.EqualTo("0"), "Newly created DB (hnmo_s9) created during failed restore must be dropped");
        }
        finally
        {
            Stop(bin, folderA);
            Delete(folderA);
        }

        // Scenario B: Pre-existing hnmo + hnmo_s9 DBs, NO hnmo_classic initially. Backup mutates hnmo (1st DB), creates new DB hnmo_classic (2nd DB) which fails mid-SQL.
        // Assert: newly created hnmo_classic DB is dropped cleanly and hnmo + hnmo_s9 + save files match exact pre-restore state!
        var folderB = NewFolder("b");
        try
        {
            var launcher = NewLauncher(folderB, bin, out var port);
            var saveDir = Path.Combine(folderB, "save");
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            await ExecSqlAsync(bin, port, "postgres", "CREATE DATABASE \"hnmo_s9\";").ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s6_state VALUES (1, 'LIVE_S6_B');").ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo_s9", "CREATE TABLE s9_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s9_state VALUES (1, 'LIVE_S9_B');").ConfigureAwait(false);

            var liveMarker = Path.Combine(saveDir, "live-marker.txt");
            var dumpPath = Path.Combine(folderB, "bad-classic-new.sql");
            var badSql = """
                -- HNMO_DB_BEGIN hnmo
                CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO s6_state VALUES (1, 'OVERWRITTEN_S6');
                -- HNMO_DB_END hnmo
                -- HNMO_DB_BEGIN hnmo_classic
                CREATE TABLE classic_state (id INT PRIMARY KEY, label TEXT);
                INSERT INTO classic_state VALUES (1, 'PARTIAL_CLASSIC');
                SELECT * FROM nonexistent_table_in_classic_section;
                -- HNMO_DB_END hnmo_classic
                """;
            await File.WriteAllTextAsync(dumpPath, badSql).ConfigureAwait(false);
            await File.WriteAllTextAsync(liveMarker, "BACKUP_SAVE_B").ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dumpPath, utcNow: new DateTimeOffset(2026, 12, 17, 5, 5, 0, TimeSpan.Zero));
            File.Delete(dumpPath);
            await File.WriteAllTextAsync(liveMarker, "LIVE_SAVE_B").ConfigureAwait(false);

            var thrownB = await CatchRestoreExceptionAsync(() =>
                launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true)).ConfigureAwait(false);
            Assert.That(thrownB, Is.Not.Null, "Restore failing on newly created hnmo_classic must abort and throw after dropping/rolling back");

            Assert.That(await File.ReadAllTextAsync(liveMarker).ConfigureAwait(false), Is.EqualTo("LIVE_SAVE_B"));
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT id || '|' || label FROM s6_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_S6_B"));
            Assert.That(await QueryScalarAsync(bin, port, "hnmo_s9", "SELECT id || '|' || label FROM s9_state;").ConfigureAwait(false), Is.EqualTo("1|LIVE_S9_B"));
            Assert.That(await QueryScalarAsync(bin, port, "postgres", "SELECT COUNT(*) FROM pg_database WHERE datname = 'hnmo_classic';").ConfigureAwait(false), Is.EqualTo("0"), "Newly created failing hnmo_classic DB must be dropped");
        }
        finally
        {
            Stop(bin, folderB);
            Delete(folderB);
        }
    }

    /// <summary>
    /// i273: a backup taken the way the host's Backup button takes it holds all four realm databases (Season 6.3 with the
    /// shared accounts, or its own hnmo_s6 next to a Shared Host, Season 9, Arena, Classic), lists them, and a restore puts every one of them back together.
    /// </summary>
    [Test]
    public async Task BackupOfAllFourRealms_ListsThemAndRestoresEveryOneAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder("four");
        try
        {
            var launcher = NewLauncher(folder, bin, out var port);
            var saveDir = Path.Combine(folder, "save");
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            string[] realms = ["hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic"];
            foreach (var db in realms.Skip(1))
            {
                await ExecSqlAsync(bin, port, "postgres", $"CREATE DATABASE \"{db}\";").ConfigureAwait(false);
            }

            foreach (var db in realms)
            {
                await ExecSqlAsync(bin, port, db, $"CREATE TABLE realm_state (id INT PRIMARY KEY, label TEXT); INSERT INTO realm_state VALUES (1, 'BACKUP_{db}');").ConfigureAwait(false);
            }

            var dumpPath = Path.Combine(saveDir, "backup-db.sql.tmp");
            await ControlEndpoints.RunPgDumpAsync(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump"), port, TestPassword, dumpPath, CancellationToken.None).ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dumpPath, utcNow: new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));
            File.Delete(dumpPath);

            Assert.That(backup.Databases, Is.EquivalentTo(realms));
            Assert.That(ControlOperations.ListBackups(saveDir).Single(b => b.FileName == backup.FileName).Databases, Is.EquivalentTo(realms));

            foreach (var db in realms)
            {
                await ExecSqlAsync(bin, port, db, $"UPDATE realm_state SET label = 'LIVE_{db}';").ConfigureAwait(false);
            }

            var outcome = await launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(outcome.Ok, Is.True, outcome.Error);
            Assert.That(outcome.DbRestored, Is.True);
            foreach (var db in realms)
            {
                Assert.That(await QueryScalarAsync(bin, port, db, "SELECT label FROM realm_state;").ConfigureAwait(false), Is.EqualTo($"BACKUP_{db}"), db);
            }
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    /// <summary>
    /// i273: an old backup with only the Season 6.3 database, restored where Season 9 has its own, is refused before
    /// anything changes (the shared accounts would go back in time while Season 9 keeps today's characters) and names
    /// the realm it lacks; restored anyway, it puts back Season 6.3 and leaves Season 9 as it is.
    /// </summary>
    [Test]
    public async Task OldBackupWithoutSeasonNine_IsRefusedUntilTheHostRestoresAnywayAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder("old");
        try
        {
            var launcher = NewLauncher(folder, bin, out var port);
            var saveDir = Path.Combine(folder, "save");
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "postgres", "CREATE DATABASE \"hnmo_s9\";").ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo", "CREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s6_state VALUES (1, 'LIVE_S6');").ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo_s9", "CREATE TABLE s9_state (id INT PRIMARY KEY, label TEXT); INSERT INTO s9_state VALUES (1, 'LIVE_S9');").ConfigureAwait(false);

            // The dump format before Season 9 had its own database: plain SQL of hnmo, no section markers.
            var dumpPath = Path.Combine(folder, "old.sql");
            await File.WriteAllTextAsync(dumpPath, "DROP TABLE IF EXISTS s6_state;\nCREATE TABLE s6_state (id INT PRIMARY KEY, label TEXT);\nINSERT INTO s6_state VALUES (1, 'OLD_S6');\n").ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dumpPath, utcNow: new DateTimeOffset(2026, 12, 19, 3, 5, 0, TimeSpan.Zero));
            Assert.That(backup.Databases, Is.EqualTo(new[] { "hnmo" }));

            var refused = await CatchRestoreExceptionAsync(() =>
                launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true)).ConfigureAwait(false);
            Assert.That(refused, Is.TypeOf<HNMO.Web.RestoreMissingRealmsException>());
            Assert.That(((HNMO.Web.RestoreMissingRealmsException)refused!).Databases, Is.EqualTo(new[] { "hnmo_s9" }));
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT label FROM s6_state;").ConfigureAwait(false), Is.EqualTo("LIVE_S6"), "nothing changes before the host chooses");

            var outcome = await launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true).ConfigureAwait(false);
            Assert.That(outcome.Ok, Is.True, outcome.Error);
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT label FROM s6_state;").ConfigureAwait(false), Is.EqualTo("OLD_S6"));
            Assert.That(await QueryScalarAsync(bin, port, "hnmo_s9", "SELECT label FROM s9_state;").ConfigureAwait(false), Is.EqualTo("LIVE_S9"));
        }
        finally
        {
            Stop(bin, folder);
            Delete(folder);
        }
    }

    /// <summary>i273: a backup made before HNMO recorded its realms lists none (unknown), not an empty list.</summary>
    [Test]
    public void BackupWithoutContentsEntry_ListsItsRealmsAsUnknown()
    {
        var folder = NewFolder("legacy");
        try
        {
            var backups = Path.Combine(folder, "save", "backups");
            Directory.CreateDirectory(backups);
            using (var zip = System.IO.Compression.ZipFile.Open(Path.Combine(backups, "hnmo-backup-20261201-010000.zip"), System.IO.Compression.ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("database.sql").Open());
                writer.Write("SELECT 1;");
            }

            Assert.That(ControlOperations.ListBackups(Path.Combine(folder, "save")).Single().Databases, Is.Null);
            var noDump = ControlOperations.CreateBackupZip(Path.Combine(folder, "save"), utcNow: new DateTimeOffset(2026, 12, 19, 3, 10, 0, TimeSpan.Zero));
            Assert.That(noDump.Databases, Is.Empty);
        }
        finally
        {
            Delete(folder);
        }
    }

    private static async Task<Exception?> CatchRestoreExceptionAsync(Func<Task<RestoreExecutionOutcome>> action)
    {
        try
        {
            var outcome = await action().ConfigureAwait(false);
            Assert.Fail($"Expected restore to throw, but returned Ok={outcome.Ok}, StatusCode={outcome.StatusCode}, ErrorKey={outcome.ErrorKey}, Error={outcome.Error}");
            return null;
        }
        catch (Exception ex) when (ex is not AssertionException)
        {
            return ex;
        }
    }

    private static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL bin folder (initdb, pg_ctl, pg_dump, psql) to run real PostgreSQL restore rollback tests.");
        }

        return bin!;
    }

    private static string NewFolder(string suffix)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hnmo-pg-rollback-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static GameLauncher NewLauncher(string folder, string bin, out int port)
    {
        port = FreePort();
        var options = new LauncherOptions
        {
            Enabled = true,
            SavePath = Path.Combine(folder, "save"),
            ServerPath = Path.Combine(folder, "server"),
            PostgresPath = bin,
            DatabasePort = port,
            DatabasePassword = TestPassword,
        };
        return new GameLauncher(options, folder, new StubLifetime(), NullLogger<GameLauncher>.Instance);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Task ExecSqlAsync(string bin, int port, string database, string sql) =>
        QueryScalarAsync(bin, port, database, sql);

    private static async Task<string> QueryScalarAsync(string bin, int port, string database, string sql)
    {
        var start = new ProcessStartInfo(
            Path.Combine(bin, OperatingSystem.IsWindows() ? "psql.exe" : "psql"),
            ["-h", "127.0.0.1", "-p", port.ToString(), "-U", "postgres", "-d", database, "-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.Environment["PGPASSWORD"] = TestPassword;
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var error = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(process.ExitCode, Is.Zero, $"psql ({database}) failed: {error}\n{output}");
        return output.Trim();
    }

    private static void Stop(string bin, string folder)
    {
        var database = Path.Combine(folder, "save", "database");
        if (File.Exists(Path.Combine(database, "postmaster.pid")))
        {
            using var process = Process.Start(new ProcessStartInfo(
                Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl"),
                ["stop", "-D", database, "-m", "fast", "-w", "-t", "30"])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            process?.WaitForExit(35_000);
        }
    }

    private static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
