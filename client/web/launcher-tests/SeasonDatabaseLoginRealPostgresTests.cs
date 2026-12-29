// <copyright file="SeasonDatabaseLoginRealPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Real PostgreSQL 16 launcher integration tests for per-season database logins (<c>i379</c> PR 2):
/// verifies <c>--prepare-db</c> owner preparation, per-season child environment stripping (<c>DB_ADMIN_*</c> removed
/// and <c>DB_SEASON_USER</c>/<c>DB_SEASON_PW</c> injected), encrypted <c>save/keys/db-logins.dat</c> recovery,
/// fallback + <c>save/db-login-fallback.json</c> banner creation, external no-<c>CREATEROLE</c> fallback with plain host notice, and
/// backup/restore clearing prepared stamps and excluding secret login files.
/// Gated on <c>HNMO_TEST_POSTGRES_BIN</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonDatabaseLoginRealPostgresTests
{
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    private const string TestPassword = "launcher-test";

    private string? _oldKeyDir;
    private string? _oldMachine;
    private bool _oldForceUnix;
    private string? _oldBackupKeyFile;
    private bool _oldBackupIgnoreEnv;

    [SetUp]
    public void SetUp()
    {
        this._oldKeyDir = SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests;
        this._oldMachine = SeasonDatabaseLoginStore.MachineEntropyOverrideForTests;
        this._oldForceUnix = SeasonDatabaseLoginStore.ForceUnixFormatForTests;
        this._oldBackupKeyFile = BackupCrypto.KeyFilePathOverrideForTests;
        this._oldBackupIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
    }

    [TearDown]
    public void TearDown()
    {
        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = this._oldKeyDir;
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = this._oldMachine;
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = this._oldForceUnix;
        BackupCrypto.KeyFilePathOverrideForTests = this._oldBackupKeyFile;
        BackupCrypto.IgnoreEnvForTests = this._oldBackupIgnoreEnv;
    }

    [Test]
    public async Task RealPostgres_StartGame_UsesPerSeasonLogins_StripsAdminVars_And_HandlesBackupRestoreAndFallbackAsync()
    {
        var bin = PostgresBin();
        var folder = NewFolder("launch");
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);

        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(folder, "unix-keys");
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "launcher-pg-machine";
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(folder, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;

        var dbPort = FreePort();
        var connectPort = ReserveBlockBase(44406, 400);
        var adminPort = ReserveBlockBase(8095, 10);
        var webPort = FreePort();
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            StandaloneSharedHostMode = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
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
        var warnings = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try
        {
            var launcher = NewLauncher(options, webDir, warnings);
            activeLauncher = launcher;

            // 1. Start Shared Host + S6 + S9 + Arena + Classic on real PG16.
            var (startedOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedOk, Is.True, startErr);

            var events = await File.ReadAllLinesAsync(eventsPath).ConfigureAwait(false);
            Assert.That(events, Has.Some.StartsWith("PREPARE_DB:"), "Initial start must invoke owner --prepare-db.");

            var expectedRoles = new[]
            {
                ("shared:shared", SeasonDatabaseLogins.SharedHostRoleFor(saveDir)),
                ("s6:realm", SeasonDatabaseLogins.SeasonSixRoleFor(saveDir)),
                ("s9:realm", SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, isSharedHost: false, saveDir)),
                ("arena:realm", SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Arena, isSharedHost: false, saveDir)),
                ("classic:realm", SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Classic, isSharedHost: false, saveDir)),
            };
            foreach (var (tag, expectedRole) in expectedRoles)
            {
                var diagNotice = SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir);
                Assert.That(
                    events,
                    Has.Some.StartsWith($"RUN:{tag}:{expectedRole}:has_season_pw:<unset>:<unset>:<unset>"),
                    $"Expected {tag} to receive {expectedRole} with DB_ADMIN_* stripped and no fallback. Notice={diagNotice}; Warnings={string.Join(" || ", warnings)}");
            }

            Assert.That(File.Exists(SeasonDatabaseLoginStore.StorePathIn(saveDir)), Is.True);
            Assert.That(SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir), Is.Null);

            // Verify every folder-scoped per-season role exists cleanly in PG16 without superuser or CREATEROLE.
            var scopedRoleListSql = string.Join(",", SeasonDatabaseLogins.AllRolesFor(saveDir).Select(r => $"'{r}'"));
            var roleFlags = await QueryScalarAsync(
                bin,
                dbPort,
                "postgres",
                $"SELECT count(*) FROM pg_roles WHERE rolname IN ({scopedRoleListSql}) AND NOT rolsuper AND NOT rolcreaterole AND NOT rolcreatedb;").ConfigureAwait(false);
            Assert.That(roleFlags, Is.EqualTo("5"));

            // Seed pre-backup probe while PG is running, then stop cleanly.
            await ExecSqlAsync(bin, dbPort, "hnmo", "CREATE TABLE IF NOT EXISTS s6_backup_probe (v text NOT NULL); INSERT INTO s6_backup_probe (v) VALUES ('before_backup');").ConfigureAwait(false);
            await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);

            // 2. Create backup zip and verify db-logins.dat / db-prepared.json are excluded; restore clears prepared stamps.
            var dumpPath = Path.Combine(folder, "multi.sql");
            var hnmoSql = string.Join(
                "\n",
                "-- HNMO_DB_BEGIN hnmo",
                "SET statement_timeout = 0;",
                "CREATE TABLE s6_backup_probe (v text NOT NULL);",
                "INSERT INTO s6_backup_probe (v) VALUES ('from_backup');",
                "-- HNMO_DB_END hnmo",
                "-- HNMO_DB_BEGIN hnmo_s6",
                "SET statement_timeout = 0;",
                "-- HNMO_DB_END hnmo_s6",
                "-- HNMO_DB_BEGIN hnmo_s9",
                "SET statement_timeout = 0;",
                "-- HNMO_DB_END hnmo_s9",
                "-- HNMO_DB_BEGIN hnmo_arena",
                "SET statement_timeout = 0;",
                "-- HNMO_DB_END hnmo_arena",
                "-- HNMO_DB_BEGIN hnmo_classic",
                "SET statement_timeout = 0;",
                "-- HNMO_DB_END hnmo_classic",
                string.Empty);
            await File.WriteAllTextAsync(dumpPath, hnmoSql).ConfigureAwait(false);
            var backup = ControlOperations.CreateBackupZip(saveDir, dumpPath);
            File.Delete(dumpPath);

            Assert.That(File.Exists(Path.Combine(saveDir, "keys", "db-prepared.json")), Is.True);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await launcher.ExecuteBackupRestoreAsync(saveDir, backup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(File.Exists(Path.Combine(saveDir, "keys", "db-prepared.json")), Is.False, "Backup restore must clear prepared stamps so next start re-prepares.");
            Assert.That(await QueryScalarAsync(bin, dbPort, "hnmo", "SELECT v FROM s6_backup_probe;").ConfigureAwait(false), Is.EqualTo("from_backup"));

            // 2b. Simulate restoring a 1.0.8 single-database backup (plain SQL without -- HNMO_DB_BEGIN markers, no keys/db-logins.dat).
            var dump108Path = Path.Combine(folder, "backup108.sql");
            var sql108 = "SET statement_timeout = 0;\nCREATE TABLE legacy_108_state (v text NOT NULL);\nINSERT INTO legacy_108_state (v) VALUES ('from_108_backup');\n";
            await File.WriteAllTextAsync(dump108Path, sql108).ConfigureAwait(false);
            var backup108 = ControlOperations.CreateBackupZip(saveDir, dump108Path);
            File.Delete(dump108Path);

            // Simulate a fresh 1.0.9 install folder restoring an older 1.0.8 backup (no db-logins.dat yet).
            File.Delete(SeasonDatabaseLoginStore.StorePathIn(saveDir));
            await launcher.ExecuteBackupRestoreAsync(saveDir, backup108.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true, allowMissingRealms: true).ConfigureAwait(false);
            Assert.That(File.Exists(Path.Combine(saveDir, "keys", "db-prepared.json")), Is.False);
            Assert.That(File.Exists(SeasonDatabaseLoginStore.StorePathIn(saveDir)), Is.False, "1.0.8 backup never carries keys/db-logins.dat.");
            Assert.That(await QueryScalarAsync(bin, dbPort, "hnmo", "SELECT v FROM legacy_108_state;").ConfigureAwait(false), Is.EqualTo("from_108_backup"));
            await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);

            // 3. After 1.0.8 backup restore (no db-logins.dat yet), next start re-prepares, provisions per-season logins, and launches cleanly.
            await File.WriteAllTextAsync(eventsPath, string.Empty).ConfigureAwait(false);
            var (restartedOk, restartErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(restartedOk, Is.True, restartErr);
            var eventsAfterRestore = await File.ReadAllLinesAsync(eventsPath).ConfigureAwait(false);
            Assert.That(eventsAfterRestore, Has.Some.StartsWith("PREPARE_DB:"), "Next launch after 1.0.8 restore must re-run --prepare-db.");
            Assert.That(eventsAfterRestore, Has.Some.StartsWith($"RUN:s9:realm:{SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, false, saveDir)}:has_season_pw:<unset>:<unset>:<unset>"));
            Assert.That(eventsAfterRestore, Has.Some.StartsWith($"RUN:classic:realm:{SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Classic, false, saveDir)}:has_season_pw:<unset>:<unset>:<unset>"));
            Assert.That(SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir), Is.Null);
            await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);

            // 4. Force secret store refusal on Unix (symlink at keys/db-logins.dat) -> falls back to host login + writes plain notice.
            if (OperatingSystem.IsLinux())
            {
                var datPath = SeasonDatabaseLoginStore.StorePathIn(saveDir);
                File.Delete(datPath);
                var decoy = Path.Combine(folder, "decoy.dat");
                await File.WriteAllTextAsync(decoy, "decoy").ConfigureAwait(false);
                File.CreateSymbolicLink(datPath, decoy);

                await File.WriteAllTextAsync(eventsPath, string.Empty).ConfigureAwait(false);
                var (fallbackOk, fallbackErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
                Assert.That(fallbackOk, Is.True, fallbackErr);

                var fallbackEvents = await File.ReadAllLinesAsync(eventsPath).ConfigureAwait(false);
                Assert.That(fallbackEvents, Has.Some.Match(@"^RUN:s9:realm:postgres:has_season_pw:.*:1$"));
                var notice = SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir);
                Assert.That(notice, Is.Not.Null);
                Assert.That(notice!.MessageEn, Is.Not.Empty);
                Assert.That(notice.MessageVi, Is.Not.Empty);
                Assert.That(notice.MessageVi, Does.Not.Contain("mùa").And.Not.Contain("máy chủ").And.Not.Contain("Mùa").And.Not.Contain("Máy chủ"));

                await launcher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);
                File.Delete(datPath);
            }

            // 5. External PG user without CREATEROLE: starts as today with a plain host notice (no error).
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            var noCreateRole = $"ext_nocreate_{Guid.NewGuid():N}"[..20];
            await ExecSqlAsync(
                bin,
                dbPort,
                "postgres",
                $"CREATE ROLE \"{noCreateRole}\" WITH LOGIN PASSWORD '{TestPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE; " +
                $"GRANT ALL ON DATABASE \"hnmo\" TO \"{noCreateRole}\"; " +
                $"GRANT ALL ON DATABASE \"hnmo_s6\" TO \"{noCreateRole}\"; " +
                $"GRANT ALL ON DATABASE \"hnmo_s9\" TO \"{noCreateRole}\"; " +
                $"GRANT ALL ON DATABASE \"hnmo_arena\" TO \"{noCreateRole}\"; " +
                $"GRANT ALL ON DATABASE \"hnmo_classic\" TO \"{noCreateRole}\";").ConfigureAwait(false);

            var extSettings = HostSettingsStore.TryLoad(settingsPath)!;
            extSettings.DatabaseUser = noCreateRole;
            HostSettingsStore.Save(settingsPath, extSettings);
            var extOptions = new LauncherOptions
            {
                Enabled = options.Enabled,
                PostgresPath = options.PostgresPath,
                ServerPath = options.ServerPath,
                SavePath = options.SavePath,
                SettingsFilePath = options.SettingsFilePath,
                DatabasePort = options.DatabasePort,
                DatabasePassword = options.DatabasePassword,
                HostSetupToken = options.HostSetupToken,
                WebPort = options.WebPort,
                AdminUrl = options.AdminUrl,
                ConnectServerPort = options.ConnectServerPort,
                StandaloneSharedHostMode = options.StandaloneSharedHostMode,
                SeasonSixEnabled = options.SeasonSixEnabled,
                SeasonNineEnabled = options.SeasonNineEnabled,
                ArenaEnabled = options.ArenaEnabled,
                ClassicEnabled = options.ClassicEnabled,
                SeasonNineDataAvailable = options.SeasonNineDataAvailable,
            };

            var extLauncher = NewLauncher(extOptions, webDir);
            SeasonDatabaseLoginStore.ClearFallbackNotice(saveDir);
            await File.WriteAllTextAsync(eventsPath, string.Empty).ConfigureAwait(false);
            var (extOk, extErr) = await extLauncher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(extOk, Is.True, extErr);

            var extEvents = await File.ReadAllLinesAsync(eventsPath).ConfigureAwait(false);
            Assert.That(extEvents, Has.Some.StartsWith($"RUN:s9:realm:{noCreateRole}:has_season_pw:").And.EndsWith(":1"));
            var extNotice = SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDir);
            Assert.That(extNotice, Is.Not.Null);
            Assert.That(extNotice!.MessageEn, Does.Contain("cannot create roles"));
            Assert.That(extNotice.MessageVi, Does.Contain("không có quyền tạo vai trò").And.Not.Contain("mùa").And.Not.Contain("máy chủ").And.Not.Contain("Mùa").And.Not.Contain("Máy chủ"));
            await extLauncher.StopGameAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (activeLauncher is not null)
            {
                try { await activeLauncher.StopGameAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            StopPgBestEffort(bin, dbDir);
            DeleteTemp(folder);
        }
    }

    [Test]
    public async Task RealPostgres_DumpWithGrants_RestoresIntoSecondEmptyClusterAndStartsWithScopedLoginsAsync()
    {
        var bin = PostgresBin();
        var root = NewFolder("xcluster");
        var folderA = Path.Combine(root, "a");
        var saveDirA = Path.Combine(folderA, "save");
        var dbDirA = Path.Combine(saveDirA, "database");
        var serverDirA = Path.Combine(folderA, "server");
        var webDirA = Path.Combine(folderA, "web");
        var folderB = Path.Combine(root, "b");
        var saveDirB = Path.Combine(folderB, "save");
        var dbDirB = Path.Combine(saveDirB, "database");
        var serverDirB = Path.Combine(folderB, "server");
        var webDirB = Path.Combine(folderB, "web");
        foreach (var d in new[] { saveDirA, serverDirA, webDirA, saveDirB, serverDirB, webDirB })
        {
            Directory.CreateDirectory(d);
        }

        SeasonDatabaseLoginStore.UnixKeyDirectoryOverrideForTests = Path.Combine(root, "unix-keys");
        SeasonDatabaseLoginStore.MachineEntropyOverrideForTests = "launcher-xcluster-machine";
        SeasonDatabaseLoginStore.ForceUnixFormatForTests = true;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(root, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;

        var dbPortA = FreePort();
        var connectPortA = ReserveBlockBase(45406, 400);
        var adminPortA = ReserveBlockBase(9105, 10);
        var webPortA = FreePort();
        var settingsPathA = Path.Combine(saveDirA, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPathA, new HostSettings
        {
            LauncherEnabled = true,
            StandaloneSharedHostMode = true,
            ConnectServerPort = connectPortA,
            AdminPort = adminPortA,
            DatabasePort = dbPortA,
            DatabasePassword = TestPassword,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });
        var eventsA = Path.Combine(folderA, "events.log");
        CompileEnvProbeServer(serverDirA, eventsA, adminPortA, connectPortA);

        var dbPortB = FreePort();
        var connectPortB = ReserveBlockBase(46406, 400);
        var adminPortB = ReserveBlockBase(9205, 10);
        var webPortB = FreePort();
        var settingsPathB = Path.Combine(saveDirB, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPathB, new HostSettings
        {
            LauncherEnabled = true,
            StandaloneSharedHostMode = true,
            ConnectServerPort = connectPortB,
            AdminPort = adminPortB,
            DatabasePort = dbPortB,
            DatabasePassword = TestPassword,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        });
        var eventsB = Path.Combine(folderB, "events.log");
        CompileEnvProbeServer(serverDirB, eventsB, adminPortB, connectPortB);

        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        GameLauncher? launcherA = null;
        GameLauncher? launcherB = null;
        try
        {
            var optionsA = new LauncherOptions
            {
                Enabled = true,
                PostgresPath = bin,
                ServerPath = serverDirA,
                SavePath = saveDirA,
                SettingsFilePath = settingsPathA,
                DatabasePort = dbPortA,
                DatabasePassword = TestPassword,
                HostSetupToken = "token-a-" + Guid.NewGuid().ToString("N")[..8],
                WebPort = webPortA,
                AdminUrl = $"http://127.0.0.1:{adminPortA}",
                ConnectServerPort = connectPortA,
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                SeasonNineDataAvailable = true,
            };
            launcherA = NewLauncher(optionsA, webDirA);
            var (okA, errA) = await launcherA.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(okA, Is.True, errA);
            await launcherA.StopGameAsync(CancellationToken.None).ConfigureAwait(false);
            await launcherA.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);

            var sharedRoleA = SeasonDatabaseLogins.SharedHostRoleFor(saveDirA);
            var s9RoleA = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, false, saveDirA);
            await ExecSqlAsync(
                bin,
                dbPortA,
                "hnmo",
                $"CREATE TABLE IF NOT EXISTS dump_cluster_probe (v text NOT NULL); INSERT INTO dump_cluster_probe (v) VALUES ('cluster_a_shared'); GRANT SELECT ON TABLE dump_cluster_probe TO \"{sharedRoleA}\"; ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT ON TABLES TO \"{sharedRoleA}\";").ConfigureAwait(false);
            await ExecSqlAsync(
                bin,
                dbPortA,
                "hnmo_s9",
                $"CREATE TABLE IF NOT EXISTS dump_cluster_probe (v text NOT NULL); INSERT INTO dump_cluster_probe (v) VALUES ('cluster_a_s9'); GRANT SELECT ON TABLE dump_cluster_probe TO \"{s9RoleA}\";").ConfigureAwait(false);

            var pgDump = Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump");
            // 1. Pre-fix dump WITHOUT --no-privileges (carries GRANT / ALTER DEFAULT PRIVILEGES referencing saveDirA's roles).
            var grantDumpParts = new StringBuilder();
            foreach (var db in new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic" })
            {
                var partFile = Path.Combine(root, $"with-grants-{db}.sql");
                await RunPgDumpRawAsync(pgDump, dbPortA, db, partFile, noPrivileges: false).ConfigureAwait(false);
                grantDumpParts.AppendLine($"-- HNMO_DB_BEGIN {db}");
                grantDumpParts.AppendLine(await File.ReadAllTextAsync(partFile).ConfigureAwait(false));
                grantDumpParts.AppendLine($"-- HNMO_DB_END {db}");
                File.Delete(partFile);
            }

            var preFixDumpPath = Path.Combine(root, "pre-fix-with-grants.sql");
            var preFixDumpText = grantDumpParts.ToString();
            Assert.That(preFixDumpText, Does.Contain(sharedRoleA), "Pre-fix pg_dump without --no-privileges must carry GRANT/ALTER DEFAULT PRIVILEGES.");
            await File.WriteAllTextAsync(preFixDumpPath, preFixDumpText).ConfigureAwait(false);
            var preFixBackup = ControlOperations.CreateBackupZip(saveDirA, preFixDumpPath, utcNow: new DateTimeOffset(2026, 12, 27, 8, 0, 0, TimeSpan.Zero));
            File.Delete(preFixDumpPath);

            // 2. Post-fix app dump via ControlEndpoints.RunPgDumpAsync (uses --no-privileges).
            var postFixDumpPath = Path.Combine(root, "post-fix-no-privs.sql");
            var agreed = await ControlEndpoints.RunPgDumpAsync(pgDump, dbPortA, TestPassword, postFixDumpPath, CancellationToken.None).ConfigureAwait(false);
            Assert.That(agreed, Is.True);
            var postFixDumpText = await File.ReadAllTextAsync(postFixDumpPath).ConfigureAwait(false);
            Assert.That(postFixDumpText, Does.Not.Contain("ALTER DEFAULT PRIVILEGES"));
            Assert.That(postFixDumpText, Does.Not.Contain(sharedRoleA));
            Assert.That(postFixDumpText, Does.Not.Contain(s9RoleA));
            var postFixBackup = ControlOperations.CreateBackupZip(saveDirA, postFixDumpPath, utcNow: new DateTimeOffset(2026, 12, 27, 8, 5, 0, TimeSpan.Zero));
            File.Delete(postFixDumpPath);

            // Copy both backup zips over to saveDirB's backups directory and stop Cluster A.
            var backupsDirB = Path.Combine(saveDirB, "backups");
            Directory.CreateDirectory(backupsDirB);
            File.Copy(Path.Combine(saveDirA, "backups", preFixBackup.FileName), Path.Combine(backupsDirB, preFixBackup.FileName), overwrite: true);
            File.Copy(Path.Combine(saveDirA, "backups", postFixBackup.FileName), Path.Combine(backupsDirB, postFixBackup.FileName), overwrite: true);
            StopPgBestEffort(bin, dbDirA);

            // 3. Bring up a brand-new empty Cluster B with NO hnmo_* roles created yet.
            var optionsB = new LauncherOptions
            {
                Enabled = true,
                PostgresPath = bin,
                ServerPath = serverDirB,
                SavePath = saveDirB,
                SettingsFilePath = settingsPathB,
                DatabasePort = dbPortB,
                DatabasePassword = TestPassword,
                HostSetupToken = "token-b-" + Guid.NewGuid().ToString("N")[..8],
                WebPort = webPortB,
                AdminUrl = $"http://127.0.0.1:{adminPortB}",
                ConnectServerPort = connectPortB,
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                SeasonNineDataAvailable = true,
            };
            launcherB = NewLauncher(optionsB, webDirB);
            await launcherB.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            var existingRolesInB = await QueryScalarAsync(bin, dbPortB, "postgres", "SELECT count(*) FROM pg_roles WHERE rolname LIKE 'hnmo\\_%' ESCAPE '\\';").ConfigureAwait(false);
            Assert.That(existingRolesInB, Is.EqualTo("0"), "Cluster B must start empty with zero pre-created hnmo_* roles.");

            // 3a. Old backup containing GRANT/ALTER DEFAULT PRIVILEGES still restores cleanly because SqlCompatPipeFilter skips those statements.
            await launcherB.ExecuteBackupRestoreAsync(saveDirB, preFixBackup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(await QueryScalarAsync(bin, dbPortB, "hnmo", "SELECT v FROM dump_cluster_probe;").ConfigureAwait(false), Is.EqualTo("cluster_a_shared"));
            Assert.That(await QueryScalarAsync(bin, dbPortB, "hnmo_s9", "SELECT v FROM dump_cluster_probe;").ConfigureAwait(false), Is.EqualTo("cluster_a_s9"));

            // 3b. New --no-privileges backup also restores cleanly into empty Cluster B.
            await ExecSqlAsync(bin, dbPortB, "hnmo", "TRUNCATE dump_cluster_probe;").ConfigureAwait(false);
            await ExecSqlAsync(bin, dbPortB, "hnmo_s9", "TRUNCATE dump_cluster_probe;").ConfigureAwait(false);
            await launcherB.ExecuteBackupRestoreAsync(saveDirB, postFixBackup.FileName, InstallIdChoice.KeepThisFolder, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(await QueryScalarAsync(bin, dbPortB, "hnmo", "SELECT v FROM dump_cluster_probe;").ConfigureAwait(false), Is.EqualTo("cluster_a_shared"));
            Assert.That(await QueryScalarAsync(bin, dbPortB, "hnmo_s9", "SELECT v FROM dump_cluster_probe;").ConfigureAwait(false), Is.EqualTo("cluster_a_s9"));

            // Re-apply Cluster B's local ports (restoring A's backup carried A's hnmo-settings.json ports).
            HostSettingsStore.Save(settingsPathB, new HostSettings
            {
                LauncherEnabled = true,
                StandaloneSharedHostMode = true,
                ConnectServerPort = connectPortB,
                AdminPort = adminPortB,
                DatabasePort = dbPortB,
                DatabasePassword = TestPassword,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            // 4. Start Cluster B and confirm its own folder-scoped logins are provisioned and active.
            var (okB, errB) = await launcherB.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(okB, Is.True, errB);
            var eventsBList = await File.ReadAllLinesAsync(eventsB).ConfigureAwait(false);
            var sharedRoleB = SeasonDatabaseLogins.SharedHostRoleFor(saveDirB);
            var s9RoleB = SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, false, saveDirB);
            Assert.That(sharedRoleB, Is.Not.EqualTo(sharedRoleA));
            Assert.That(eventsBList, Has.Some.StartsWith($"RUN:shared:shared:{sharedRoleB}:has_season_pw:<unset>:<unset>:<unset>"));
            Assert.That(eventsBList, Has.Some.StartsWith($"RUN:s9:realm:{s9RoleB}:has_season_pw:<unset>:<unset>:<unset>"));
            Assert.That(SeasonDatabaseLoginStore.TryReadFallbackNotice(saveDirB), Is.Null);
            await launcherB.StopGameAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (launcherA is not null)
            {
                try { await launcherA.StopGameAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }
            if (launcherB is not null)
            {
                try { await launcherB.StopGameAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            StopPgBestEffort(bin, dbDirA);
            StopPgBestEffort(bin, dbDirB);
            DeleteTemp(root);
        }
    }

    private static async Task RunPgDumpRawAsync(string pgDumpPath, int port, string database, string outFile, bool noPrivileges)
    {
        var start = new ProcessStartInfo(pgDumpPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-h");
        start.ArgumentList.Add("127.0.0.1");
        start.ArgumentList.Add("-p");
        start.ArgumentList.Add(port.ToString());
        start.ArgumentList.Add("-U");
        start.ArgumentList.Add("postgres");
        start.ArgumentList.Add("--no-owner");
        if (noPrivileges)
        {
            start.ArgumentList.Add("--no-privileges");
        }
        start.ArgumentList.Add("-d");
        start.ArgumentList.Add(database);
        start.ArgumentList.Add("-f");
        start.ArgumentList.Add(outFile);
        start.Environment["PGPASSWORD"] = TestPassword;
        using var process = Process.Start(start)!;
        var err = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        Assert.That(process.ExitCode, Is.Zero, $"pg_dump ({database}) failed: {err}");
    }

    private static GameLauncher NewLauncher(LauncherOptions options, string webDir, System.Collections.Concurrent.ConcurrentQueue<string>? warnings = null)
        => new(options, webDir, new StubLifetime(), warnings is null ? NullLogger<GameLauncher>.Instance : new CapturingLogger<GameLauncher>(warnings))
        {
            OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
        };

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
                                if (attempt >= 499)
                                {
                                    throw;
                                }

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
                    string dbPwState = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DB_SEASON_PW")) ? "<unset>" : "has_season_pw";
                    string adminUser = Environment.GetEnvironmentVariable("DB_ADMIN_USER") ?? "<unset>";
                    string adminPwState = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DB_ADMIN_PW")) ? "<unset>" : "has_admin_pw";
                    string fallback = Environment.GetEnvironmentVariable("HNMO_DB_LOGIN_FALLBACK") ?? "<unset>";
                    Append(eventsPath, "RUN:" + season + ":" + mode + ":" + dbUser + ":" + dbPwState + ":" + adminUser + ":" + adminPwState + ":" + fallback);

                    string urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? ("http://127.0.0.1:{{baseAdminPort}}");
                    int adminPort = new Uri(urls.Split(';')[0]).Port;
                    int csOffset = season == "s9" ? 100 : (season == "arena" ? 200 : (season == "classic" ? 300 : 0));
                    int csPort = mode == "realm" ? 0 : ({{baseConnectPort}} + csOffset);

                    TcpListener adminListener = new TcpListener(IPAddress.Loopback, adminPort);
                    adminListener.Start();
                    TcpListener csListener = csPort > 0 ? new TcpListener(IPAddress.Loopback, csPort) : null;
                    if (csListener != null)
                    {
                        csListener.Start();
                    }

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
                    try
                    {
                        if (csListener != null)
                        {
                            csListener.Stop();
                        }
                    }
                    catch { }
                    return 0;
                }
            }
            """;

        MultiRealmRealPostgresAndConcurrencyTests.CompileStubExe(serverDir, "HNMO.Startup.exe", source);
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

    /// <summary>
    /// i524: <see cref="GameLauncher.RunOwnerPrepareDatabaseStepAsync"/> kills the preparation process
    /// when the timeout expires instead of leaving it running beside the realm.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RunOwnerPrepareDatabaseStepAsync_TerminatesChildProcessOnTimeoutAsync()
    {
        var folder = NewFolder("prep-timeout");
        var pidFile = Path.Combine(folder, "prep.pid");
        var serverDir = Path.Combine(folder, "server");
        var saveDir = Path.Combine(folder, "save");
        var webDir = Path.Combine(folder, "web");
        var pgDir = Path.Combine(folder, "postgres");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(pgDir);

        try
        {
            var stubSource = $$"""
using System;
using System.IO;
using System.Threading;

class Program
{
    static int Main(string[] args)
    {
        File.WriteAllText(@"{{pidFile}}", Environment.ProcessId.ToString());
        Thread.Sleep(30000);
        return 0;
    }
}
""";
            var stubCsproj = """
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AssemblyName>HNMO.Startup</AssemblyName>
  </PropertyGroup>
</Project>
""";
            var stubSrcDir = Path.Combine(folder, "stub-src");
            Directory.CreateDirectory(stubSrcDir);
            await File.WriteAllTextAsync(Path.Combine(stubSrcDir, "Program.cs"), stubSource).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(stubSrcDir, "HNMO.Startup.csproj"), stubCsproj).ConfigureAwait(false);

            var build = Process.Start(new ProcessStartInfo("dotnet", ["build", stubSrcDir, "-c", "Release", "-o", serverDir])
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!;
            await build.WaitForExitAsync().ConfigureAwait(false);
            Assert.That(build.ExitCode, Is.Zero, "Failed to build timeout stub");

            var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                DatabasePort = 5432,
                DatabaseName = "hnmo",
                DatabasePassword = TestPassword,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                PostgresPath = pgDir,
                ServerPath = serverDir,
                SavePath = saveDir,
                SettingsFilePath = settingsPath,
                DatabasePort = 5432,
                DatabasePassword = TestPassword,
                HostSetupToken = "test-token",
                WebPort = 18080,
                AdminUrl = "http://127.0.0.1:18095",
                ConnectServerPort = 48006,
                StandaloneSharedHostMode = true,
                SeasonSixEnabled = true,
            };
            var launcher = NewLauncher(options, webDir);

            var prepared = await launcher.RunOwnerPrepareDatabaseStepAsync(
                HnmoSeasonInstance.Classic,
                isSharedHost: false,
                passInitWorld: false,
                splitSeasonSix: true,
                gameAddress: null,
                CancellationToken.None,
                timeoutOverride: TimeSpan.FromMilliseconds(300)).ConfigureAwait(false);

            Assert.That(prepared, Is.False);
            Assert.That(File.Exists(pidFile), Is.True, "Stub prepare process should have started before timeout.");
            var pid = int.Parse((await File.ReadAllTextAsync(pidFile).ConfigureAwait(false)).Trim());
            await Task.Delay(300).ConfigureAwait(false);
            var stillAlive = false;
            try
            {
                using var p = Process.GetProcessById(pid);
                stillAlive = !p.HasExited;
            }
            catch (ArgumentException)
            {
                stillAlive = false;
            }
            Assert.That(stillAlive, Is.False, $"Timed-out preparation process PID {pid} should have been terminated.");
        }
        finally
        {
            DeleteTemp(folder);
        }
    }

    private static int ReserveBlockBase(int startPort, int span)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var basePort = FreePort();
            var listeners = new List<TcpListener>();
            try
            {
                var ok = true;
                for (var offset = 0; offset <= span; offset += 100)
                {
                    if (offset == 0 && span < 100)
                    {
                        for (var a = 0; a <= span; a++)
                        {
                            var l = new TcpListener(IPAddress.Loopback, basePort + a);
                            l.Start();
                            listeners.Add(l);
                        }

                        ok = true;
                        break;
                    }
                }

                if (span >= 100)
                {
                    foreach (var o in new[] { 0, 100, 200, 300, 400 })
                    {
                        var l = new TcpListener(IPAddress.Loopback, basePort + o);
                        l.Start();
                        listeners.Add(l);
                    }
                }

                if (ok)
                {
                    foreach (var l in listeners)
                    {
                        l.Stop();
                    }

                    return basePort;
                }
            }
            catch
            {
                foreach (var l in listeners)
                {
                    try { l.Stop(); } catch { }
                }
            }
        }

        return startPort + 10000;
    }

    private static string NewFolder(string suffix)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"hnmo-launcher-login-{suffix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static async Task ExecSqlAsync(string bin, int port, string database, string sql)
        => await QueryScalarAsync(bin, port, database, sql).ConfigureAwait(false);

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

    private static void DeleteTemp(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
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

    private sealed class CapturingLogger<T>(System.Collections.Concurrent.ConcurrentQueue<string> messages) : Microsoft.Extensions.Logging.ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                messages.Enqueue($"{logLevel}: {formatter(state, exception)} {(exception is null ? string.Empty : exception.ToString())}");
            }
        }
    }
}
