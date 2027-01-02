// <copyright file="CustomDatabaseNameRealPostgresTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Real PostgreSQL end-to-end tests for custom host <c>DatabaseName</c> (i517) across all 4 realms,
/// launch plan, backup (<c>pg_dump</c>), restore, and open coin settlement.
/// </summary>
[TestFixture]
public sealed class CustomDatabaseNameRealPostgresTests
{
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    private const string TestPassword = "CustomDbTestPassword!42";
    private const string CustomDb = "hnmo_custom_test";

    [Test]
    public async Task CustomDatabaseName_FreshAndUpdated_FourRealms_LaunchBackupAndRestore_WorkWithRealPostgres()
    {
        var bin = PostgresBin();
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-i517-" + Guid.NewGuid().ToString("N")[..8]);
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        var saveDir = Path.Combine(folder, "save");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(saveDir);

        var dbPort = FreePort();
        var webPort = FreePort();
        var adminPort = ReserveBlockBase(31000, 400);
        var connectPort = ReserveBlockBase(44405, 400);
        var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");

        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            AdminPort = adminPort,
            ConnectServerPort = connectPort,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            DatabaseName = CustomDb,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });

        var eventsPath = Path.Combine(folder, "launcher-events.log");
        CompileEnvProbeServer(serverDir, eventsPath, adminPort, connectPort);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = bin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            HostSetupToken = "token-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            SeasonNineDataAvailable = true,
        };

        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        GameLauncher? activeLauncher = null;
        var warnings = new ConcurrentQueue<string>();

        try
        {
            var launcher = NewLauncher(options, webDir, warnings);
            activeLauncher = launcher;

            // 1. Verify launch plan resolves custom DB name for shared + all 4 realms.
            Assert.That(launcher.SharedDatabaseName(), Is.EqualTo(CustomDb));
            var plan = launcher.BuildLaunchProcessPlan();
            Assert.That(plan.StartsSharedHostFirst, Is.True);
            Assert.That(plan.SharedHostEnvironment, Is.Not.Null);
            Assert.That(plan.SharedHostEnvironment!["HNMO_SHARED_DB_NAME"], Is.EqualTo(CustomDb));
            foreach (var season in new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic })
            {
                var expectedRealmDb = $"{CustomDb}_{season}";
                Assert.That(
                    plan.Realms.Any(p => p.Season == season && p.DatabaseName == expectedRealmDb),
                    Is.True,
                    $"Expected launch plan for {season} to target {expectedRealmDb}.");
            }

            // 2. Fresh launch on real PG16 creates custom DB (not default "hnmo") and starts all 4 realms + shared host.
            var (startedOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedOk, Is.True, startErr);

            var events = await File.ReadAllLinesAsync(eventsPath).ConfigureAwait(false);
            Assert.That(events, Has.Some.StartsWith("PREPARE_DB:"), "Fresh start must invoke --prepare-db.");
            Assert.That(await QueryScalarAsync(bin, dbPort, "postgres", $"SELECT count(*) FROM pg_database WHERE datname = '{CustomDb}';").ConfigureAwait(false), Is.EqualTo("1"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "postgres", "SELECT count(*) FROM pg_database WHERE datname = 'hnmo';").ConfigureAwait(false), Is.EqualTo("0"));

            // 3. Ensure all 4 realm custom databases exist and seed probe rows in each.
            foreach (var suffix in new[] { "s6", "s9", "arena", "classic" })
            {
                var realmDb = $"{CustomDb}_{suffix}";
                if (await QueryScalarAsync(bin, dbPort, "postgres", $"SELECT count(*) FROM pg_database WHERE datname = '{realmDb}';").ConfigureAwait(false) == "0")
                {
                    await ExecSqlAsync(bin, dbPort, "postgres", $"CREATE DATABASE \"{realmDb}\";").ConfigureAwait(false);
                }

                await ExecSqlAsync(bin, dbPort, realmDb, $"CREATE TABLE IF NOT EXISTS probe_{suffix} (v text NOT NULL); INSERT INTO probe_{suffix} (v) VALUES ('live_{suffix}');").ConfigureAwait(false);
            }

            await ExecSqlAsync(bin, dbPort, CustomDb, "CREATE TABLE IF NOT EXISTS shared_probe (v text NOT NULL); INSERT INTO shared_probe (v) VALUES ('live_shared');").ConfigureAwait(false);

            var discovered = await DatabaseRestoreCoordinator.DiscoverExistingAllowlistedDatabasesAsync(
                Path.Combine(bin, OperatingSystem.IsWindows() ? "psql.exe" : "psql"),
                dbPort,
                TestPassword,
                CancellationToken.None,
                baseDatabaseName: CustomDb).ConfigureAwait(false);
            Assert.That(
                discovered,
                Is.EquivalentTo(new[] { CustomDb, $"{CustomDb}_s6", $"{CustomDb}_s9", $"{CustomDb}_arena", $"{CustomDb}_classic" }));

            // 4. Backup via ControlEndpoints.RunPgDumpAsync includes all 5 custom databases.
            var dumpOutPath = Path.Combine(folder, "backup-dump.sql");
            await ControlEndpoints.RunPgDumpAsync(
                Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump"),
                dbPort,
                TestPassword,
                dumpOutPath,
                CancellationToken.None,
                baseDatabaseName: CustomDb).ConfigureAwait(false);

            var dumpText = await File.ReadAllTextAsync(dumpOutPath).ConfigureAwait(false);
            foreach (var dbName in new[] { CustomDb, $"{CustomDb}_s6", $"{CustomDb}_s9", $"{CustomDb}_arena", $"{CustomDb}_classic" })
            {
                Assert.That(dumpText, Does.Contain($"-- HNMO_DB_BEGIN {dbName}"));
                Assert.That(dumpText, Does.Contain($"-- HNMO_DB_END {dbName}"));
            }

            var backup = ControlOperations.CreateBackupZip(saveDir, dumpOutPath);
            File.Delete(dumpOutPath);

            // Mutate live data after backup so restore proves rollback to backup state across all 5 DBs.
            await ExecSqlAsync(bin, dbPort, CustomDb, "TRUNCATE shared_probe; INSERT INTO shared_probe (v) VALUES ('mutated');").ConfigureAwait(false);
            await ExecSqlAsync(bin, dbPort, $"{CustomDb}_s6", "TRUNCATE probe_s6; INSERT INTO probe_s6 (v) VALUES ('mutated_s6');").ConfigureAwait(false);

            // 5. Restore backup and verify all 5 custom databases are restored cleanly.
            var outcome = await launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(outcome.Ok, Is.True, outcome.Error);
            Assert.That(outcome.DbRestored, Is.True);

            Assert.That(await QueryScalarAsync(bin, dbPort, CustomDb, "SELECT v FROM shared_probe;").ConfigureAwait(false), Is.EqualTo("live_shared"));
            Assert.That(await QueryScalarAsync(bin, dbPort, $"{CustomDb}_s6", "SELECT v FROM probe_s6;").ConfigureAwait(false), Is.EqualTo("live_s6"));
            Assert.That(await QueryScalarAsync(bin, dbPort, $"{CustomDb}_s9", "SELECT v FROM probe_s9;").ConfigureAwait(false), Is.EqualTo("live_s9"));
            Assert.That(await QueryScalarAsync(bin, dbPort, $"{CustomDb}_arena", "SELECT v FROM probe_arena;").ConfigureAwait(false), Is.EqualTo("live_arena"));
            Assert.That(await QueryScalarAsync(bin, dbPort, $"{CustomDb}_classic", "SELECT v FROM probe_classic;").ConfigureAwait(false), Is.EqualTo("live_classic"));

            // 6. Verify 1.0.8 single-database (plain SQL, no HNMO_DB_BEGIN markers) backup also restores into CustomDb without refusal.
            var legacyDumpPath = Path.Combine(folder, "legacy-108.sql");
            await File.WriteAllTextAsync(
                legacyDumpPath,
                "CREATE TABLE legacy_108_custom (v text NOT NULL);\nINSERT INTO legacy_108_custom (v) VALUES ('restored_108_custom');\n").ConfigureAwait(false);
            var legacyBackup = ControlOperations.CreateBackupZip(saveDir, legacyDumpPath);
            File.Delete(legacyDumpPath);

            var legacyOutcome = await launcher.ExecuteBackupRestoreAsync(saveDir, legacyBackup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true).ConfigureAwait(false);
            Assert.That(legacyOutcome.Ok, Is.True, legacyOutcome.Error);
            Assert.That(legacyOutcome.DbRestored, Is.True);
            Assert.That(await QueryScalarAsync(bin, dbPort, CustomDb, "SELECT v FROM legacy_108_custom;").ConfigureAwait(false), Is.EqualTo("restored_108_custom"));

            // 7. Verify OpenCoinChanges works with custom database name.
            Assert.That(await OpenCoinChanges.SettleStoppedOnLaunchAsync("127.0.0.1", dbPort, "postgres", TestPassword, CustomDb, CancellationToken.None).ConfigureAwait(false), Is.EqualTo(0));
            Assert.That(await OpenCoinChanges.SettleAsync("127.0.0.1", dbPort, "postgres", TestPassword, discovered.ToArray(), CancellationToken.None, CustomDb).ConfigureAwait(false), Is.EqualTo(0));

            // 7. Re-start after restore succeeds on custom DB name.
            var (restartedOk, restartErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(restartedOk, Is.True, restartErr);
            await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            if (activeLauncher is not null)
            {
                try { await activeLauncher.StopGameAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }

            StopPgBestEffort(bin, Path.Combine(saveDir, "database"));

            try { Directory.Delete(folder, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task CrossDatabaseNameRestore_RemapsHnmoAndCustomBackups_AndPreservesDefaultMismatchRefusal_WithRealPostgres()
    {
        var bin = PostgresBin();
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-i517b-" + Guid.NewGuid().ToString("N")[..8]);
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        var saveDir = Path.Combine(folder, "save");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(saveDir);

        var dbPort = FreePort();
        var webPort = FreePort();
        var adminPort = ReserveBlockBase(31400, 400);
        var connectPort = ReserveBlockBase(44805, 400);
        var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");

        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            AdminPort = adminPort,
            ConnectServerPort = connectPort,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            DatabaseName = "hnmo",
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });

        var eventsPath = Path.Combine(folder, "launcher-events.log");
        CompileEnvProbeServer(serverDir, eventsPath, adminPort, connectPort);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = bin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            HostSetupToken = "token-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            SeasonNineDataAvailable = true,
        };

        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        GameLauncher? activeLauncher = null;
        var warnings = new ConcurrentQueue<string>();

        try
        {
            var launcher = NewLauncher(options, webDir, warnings);
            activeLauncher = launcher;

            // 1. Start on default "hnmo" to initialize isolated PG16 instance, then seed all 5 "hnmo*" DBs and take a backup.
            var (startedOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedOk, Is.True, startErr);

            foreach (var suffix in new[] { "s6", "s9", "arena", "classic" })
            {
                var realmDb = $"hnmo_{suffix}";
                if (await QueryScalarAsync(bin, dbPort, "postgres", $"SELECT count(*) FROM pg_database WHERE datname = '{realmDb}';").ConfigureAwait(false) == "0")
                {
                    await ExecSqlAsync(bin, dbPort, "postgres", $"CREATE DATABASE \"{realmDb}\";").ConfigureAwait(false);
                }

                await ExecSqlAsync(bin, dbPort, realmDb, $"CREATE TABLE IF NOT EXISTS probe_{suffix} (v text NOT NULL); TRUNCATE probe_{suffix}; INSERT INTO probe_{suffix} (v) VALUES ('from_hnmo_{suffix}');").ConfigureAwait(false);
            }

            await ExecSqlAsync(bin, dbPort, "hnmo", "CREATE TABLE IF NOT EXISTS shared_probe (v text NOT NULL); TRUNCATE shared_probe; INSERT INTO shared_probe (v) VALUES ('from_hnmo_shared');").ConfigureAwait(false);

            var hnmoDumpPath = Path.Combine(folder, "hnmo-dump.sql");
            await ControlEndpoints.RunPgDumpAsync(
                Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump"),
                dbPort,
                TestPassword,
                hnmoDumpPath,
                CancellationToken.None,
                baseDatabaseName: "hnmo").ConfigureAwait(false);
            var hnmoBackup = ControlOperations.CreateBackupZip(saveDir, hnmoDumpPath);
            File.Delete(hnmoDumpPath);

            // Drop "hnmo*" DBs while PG is still running so we prove cross-DB restore does not recreate "hnmo" and only creates "beta_target*".
            foreach (var db in new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic" })
            {
                await ExecSqlAsync(bin, dbPort, "postgres", $"DROP DATABASE IF EXISTS \"{db}\";").ConfigureAwait(false);
            }

            await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);

            // 2. Switch configured DatabaseName to "beta_target".
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                AdminPort = adminPort,
                ConnectServerPort = connectPort,
                DatabasePort = dbPort,
                DatabasePassword = TestPassword,
                DatabaseName = "beta_target",
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            // 3. Default restore (allowDatabaseNameRemap: false) must still refuse with 409 restoreDatabaseNameMismatch (1.0.9 rule).
            var refused = await launcher.ExecuteBackupRestoreAsync(
                saveDir,
                hnmoBackup.FileName,
                InstallIdChoice.KeepThisFolder,
                allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(refused.Ok, Is.False);
            Assert.That(refused.StatusCode, Is.EqualTo(409));
            Assert.That(refused.ErrorKey, Is.EqualTo("restoreDatabaseNameMismatch"));

            // 4. Opt-in cross-DB restore (allowDatabaseNameRemap: true) maps hnmo* -> beta_target* cleanly.
            var remappedFromHnmo = await launcher.ExecuteBackupRestoreAsync(
                saveDir,
                hnmoBackup.FileName,
                InstallIdChoice.KeepThisFolder,
                allowDatabaseRestore: true,
                allowDatabaseNameRemap: true).ConfigureAwait(false);
            Assert.That(remappedFromHnmo.Ok, Is.True, remappedFromHnmo.Error);
            Assert.That(remappedFromHnmo.DbRestored, Is.True);

            Assert.That(await QueryScalarAsync(bin, dbPort, "postgres", "SELECT count(*) FROM pg_database WHERE datname = 'hnmo';").ConfigureAwait(false), Is.EqualTo("0"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "beta_target", "SELECT v FROM shared_probe;").ConfigureAwait(false), Is.EqualTo("from_hnmo_shared"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "beta_target_s6", "SELECT v FROM probe_s6;").ConfigureAwait(false), Is.EqualTo("from_hnmo_s6"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "beta_target_s9", "SELECT v FROM probe_s9;").ConfigureAwait(false), Is.EqualTo("from_hnmo_s9"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "beta_target_arena", "SELECT v FROM probe_arena;").ConfigureAwait(false), Is.EqualTo("from_hnmo_arena"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "beta_target_classic", "SELECT v FROM probe_classic;").ConfigureAwait(false), Is.EqualTo("from_hnmo_classic"));
            var afterBeta = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(afterBeta.DatabaseName, Is.EqualTo("beta_target"));
            Assert.That(afterBeta.DatabasePort, Is.EqualTo(dbPort));
            Assert.That(afterBeta.AdminPort, Is.EqualTo(adminPort));
            Assert.That(afterBeta.ConnectServerPort, Is.EqualTo(connectPort));

            // 5. Take a backup of "beta_target*", switch to "gamma_target", and remap custom -> different custom.
            var betaDumpPath = Path.Combine(folder, "beta-dump.sql");
            await ControlEndpoints.RunPgDumpAsync(
                Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump"),
                dbPort,
                TestPassword,
                betaDumpPath,
                CancellationToken.None,
                baseDatabaseName: "beta_target").ConfigureAwait(false);
            var betaBackup = ControlOperations.CreateBackupZip(saveDir, betaDumpPath, utcNow: DateTimeOffset.UtcNow.AddMinutes(1));
            File.Delete(betaDumpPath);

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                AdminPort = adminPort,
                ConnectServerPort = connectPort,
                DatabasePort = dbPort,
                DatabasePassword = TestPassword,
                DatabaseName = "gamma_target",
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            var remappedCustomToCustom = await launcher.ExecuteBackupRestoreAsync(
                saveDir,
                betaBackup.FileName,
                InstallIdChoice.KeepThisFolder,
                allowDatabaseRestore: true,
                allowDatabaseNameRemap: true).ConfigureAwait(false);
            Assert.That(remappedCustomToCustom.Ok, Is.True, remappedCustomToCustom.Error);
            Assert.That(remappedCustomToCustom.DbRestored, Is.True);

            Assert.That(await QueryScalarAsync(bin, dbPort, "gamma_target", "SELECT v FROM shared_probe;").ConfigureAwait(false), Is.EqualTo("from_hnmo_shared"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "gamma_target_s6", "SELECT v FROM probe_s6;").ConfigureAwait(false), Is.EqualTo("from_hnmo_s6"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "gamma_target_s9", "SELECT v FROM probe_s9;").ConfigureAwait(false), Is.EqualTo("from_hnmo_s9"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "gamma_target_arena", "SELECT v FROM probe_arena;").ConfigureAwait(false), Is.EqualTo("from_hnmo_arena"));
            Assert.That(await QueryScalarAsync(bin, dbPort, "gamma_target_classic", "SELECT v FROM probe_classic;").ConfigureAwait(false), Is.EqualTo("from_hnmo_classic"));
            var afterGamma = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(afterGamma.DatabaseName, Is.EqualTo("gamma_target"));
            Assert.That(afterGamma.DatabasePort, Is.EqualTo(dbPort));
            Assert.That(afterGamma.AdminPort, Is.EqualTo(adminPort));
            Assert.That(afterGamma.ConnectServerPort, Is.EqualTo(connectPort));

            // 6. Start after cross-DB restore succeeds on "gamma_target".
            var (restartedOk, restartErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(restartedOk, Is.True, restartErr);
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.DatabaseName, Is.EqualTo("gamma_target"));
            await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            if (activeLauncher is not null)
            {
                try { await activeLauncher.StopGameAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }

            StopPgBestEffort(bin, Path.Combine(saveDir, "database"));

            try { Directory.Delete(folder, recursive: true); } catch { }
        }
    }

    private static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "initdb.exe" : "initdb")))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL 16 bin directory.");
        }

        return bin!;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static int ReserveBlockBase(int startPort, int span)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var basePort = FreePort();
            var listeners = new List<TcpListener>();
            try
            {
                if (span >= 100)
                {
                    foreach (var o in new[] { 0, 100, 200, 300, 400 })
                    {
                        var l = new TcpListener(IPAddress.Loopback, basePort + o);
                        l.Start();
                        listeners.Add(l);
                    }
                }
                else
                {
                    for (var a = 0; a <= span; a++)
                    {
                        var l = new TcpListener(IPAddress.Loopback, basePort + a);
                        l.Start();
                        listeners.Add(l);
                    }
                }

                foreach (var l in listeners)
                {
                    l.Stop();
                }

                return basePort;
            }
            catch
            {
                foreach (var l in listeners)
                {
                    try { l.Stop(); } catch { }
                }
            }
        }

        return startPort;
    }

    private static GameLauncher NewLauncher(LauncherOptions options, string webDir, ConcurrentQueue<string> warnings)
        => new(options, webDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
        {
            OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
        };

    private static void StopPgBestEffort(string bin, string dbDir)
    {
        if (File.Exists(Path.Combine(dbDir, "postmaster.pid")))
        {
            using var proc = Process.Start(new ProcessStartInfo(
                Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl"),
                ["stop", "-D", dbDir, "-m", "fast", "-w", "-t", "30"])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            proc?.WaitForExit(35_000);
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private static async Task ExecSqlAsync(string bin, int port, string database, string sql)
    {
        var psql = Path.Combine(bin, OperatingSystem.IsWindows() ? "psql.exe" : "psql");
        var psi = new ProcessStartInfo(psql)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment["PGPASSWORD"] = TestPassword;
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(database);
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("ON_ERROR_STOP=1");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(sql);
        using var proc = Process.Start(psi)!;
        var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(proc.ExitCode, Is.EqualTo(0), $"psql failed on {database}: {stderr}\n{stdout}");
    }

    private static async Task<string> QueryScalarAsync(string bin, int port, string database, string sql)
    {
        var psql = Path.Combine(bin, OperatingSystem.IsWindows() ? "psql.exe" : "psql");
        var psi = new ProcessStartInfo(psql)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment["PGPASSWORD"] = TestPassword;
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(database);
        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add("-A");
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("ON_ERROR_STOP=1");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(sql);
        using var proc = Process.Start(psi)!;
        var stdout = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(proc.ExitCode, Is.EqualTo(0), $"psql query failed on {database}: {stderr}\n{stdout}");
        return stdout.Trim();
    }

    private static void CompileEnvProbeServer(string serverDir, string eventsPath, int baseAdminPort, int baseConnectPort)
    {
        var source = $$"""
            using System;
            using System.IO;
            using System.Net;
            using System.Net.Sockets;
            using System.Text;

            class Program
            {
                static readonly object Gate = new object();

                static void Append(string path, string line)
                {
                    lock (Gate)
                    {
                        for (int attempt = 0; attempt < 500; attempt++)
                        {
                            try
                            {
                                using (var lockStream = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                                {
                                    File.AppendAllLines(path, new[] { line });
                                    return;
                                }
                            }
                            catch (IOException)
                            {
                                if (attempt >= 499) throw;
                                System.Threading.Thread.Sleep(10);
                            }
                        }
                    }
                }

                static int Main(string[] args)
                {
                    string eventsPath = @"{{eventsPath}}";
                    string season = (Environment.GetEnvironmentVariable("HNMO_SEASON") ?? "s6").Trim().ToLowerInvariant();
                    string mode = (Environment.GetEnvironmentVariable("HNMO_HOST_MODE") ?? "all-in-one").Trim().ToLowerInvariant();
                    if (mode == "shared") season = "shared";

                    if (Array.IndexOf(args, "--prepare-db") >= 0)
                    {
                        string adminInPrepare = Environment.GetEnvironmentVariable("DB_ADMIN_USER") ?? "<unset>";
                        Append(eventsPath, "PREPARE_DB:" + season + ":" + adminInPrepare);
                        return 0;
                    }

                    string dbUser = Environment.GetEnvironmentVariable("DB_SEASON_USER") ?? "<unset>";
                    Append(eventsPath, "RUN:" + season + ":" + mode + ":" + dbUser);

                    string urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? ("http://127.0.0.1:{{baseAdminPort}}");
                    int adminPort = new Uri(urls.Split(';')[0]).Port;
                    int csOffset = season == "s9" ? 100 : (season == "arena" ? 200 : (season == "classic" ? 300 : 0));
                    int csPort = mode == "realm" ? 0 : ({{baseConnectPort}} + csOffset);

                    TcpListener adminListener = new TcpListener(IPAddress.Loopback, adminPort);
                    adminListener.Start();
                    TcpListener csListener = csPort > 0 ? new TcpListener(IPAddress.Loopback, csPort) : null;
                    if (csListener != null) csListener.Start();

                    string shutdownToken = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN") ?? "";
                    bool running = true;
                    while (running)
                    {
                        TcpClient client;
                        try { client = adminListener.AcceptTcpClient(); }
                        catch { break; }
                        using (client)
                        {
                            try
                            {
                                var ns = client.GetStream();
                                ns.ReadTimeout = 2000;
                                byte[] buf = new byte[4096];
                                int read = ns.Read(buf, 0, buf.Length);
                                if (read <= 0) continue;
                                string reqText = Encoding.UTF8.GetString(buf, 0, read);
                                string first = reqText.Split('\n')[0].Trim();
                                if (first.StartsWith("POST /api/internal/shutdown", StringComparison.OrdinalIgnoreCase)
                                    && (string.IsNullOrEmpty(shutdownToken) || reqText.IndexOf(shutdownToken, StringComparison.Ordinal) >= 0))
                                {
                                    running = false;
                                }

                                byte[] body = Encoding.UTF8.GetBytes("{\"ok\":true}");
                                byte[] hdr = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                                ns.Write(hdr, 0, hdr.Length);
                                ns.Write(body, 0, body.Length);
                            }
                            catch
                            {
                            }
                        }
                    }

                    try { adminListener.Stop(); } catch { }
                    try { if (csListener != null) csListener.Stop(); } catch { }
                    return 0;
                }
            }
            """;

        MultiRealmRealPostgresAndConcurrencyTests.CompileStubExe(serverDir, "HNMO.Startup.exe", source);
    }
}
