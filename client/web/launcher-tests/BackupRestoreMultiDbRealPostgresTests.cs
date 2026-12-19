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
                launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true)).ConfigureAwait(false);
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
