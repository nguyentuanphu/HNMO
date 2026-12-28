// <copyright file="MultiRealmRealPostgresAndConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Real PostgreSQL multi-realm lifecycle tests (gated on <c>HNMO_TEST_POSTGRES_BIN</c>), deterministic concurrent
/// start/stop/restart serialization tests, and 4-realm isolation verification.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class MultiRealmRealPostgresAndConcurrencyTests
{
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    internal const string TestPassword = "launcher-test";

    /// <summary>Writes what the launcher does with the time into the test's output.</summary>
    internal sealed class TimedLogger : ILogger<GameLauncher>
    {
        private readonly TextWriter _output = TestContext.Out;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this._output.WriteLine($"{DateTime.Now:HH:mm:ss.f} {formatter(state, exception)}");
    }

    [Test]
    public async Task RealPostgres_EnsureRunning_AllFourRealmDbs_ConnectionLimits_GracefulStop_And_RestartRecoveryAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-multi-life");
        var port = FreeEphemeralPort();
        var dbDir = Path.Combine(folder, "save", "database");
        var saveDir = Path.Combine(folder, "save");
        var serverDir = Path.Combine(folder, "server");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);

        int? firstPostmasterPid = null;
        int? recoveredPostmasterPid = null;
        try
        {
            var launcher = NewRealPostgresLauncher(folder, bin, port);

            // Concurrent EnsureDatabaseRunningAsync calls must serialize cleanly without double-initdb races.
            await Task.WhenAll(
                launcher.EnsureDatabaseRunningAsync(CancellationToken.None),
                launcher.EnsureDatabaseRunningAsync(CancellationToken.None),
                launcher.EnsureDatabaseRunningAsync(CancellationToken.None)).ConfigureAwait(false);

            firstPostmasterPid = ReadPostmasterPid(dbDir);
            Assert.That(firstPostmasterPid, Is.GreaterThan(0));
            Assert.That(File.Exists(Path.Combine(dbDir, "PG_VERSION")), Is.True, "PG_VERSION must exist in target database directory after initdb move");
            Assert.That(Directory.GetDirectories(saveDir, "database.init-*"), Is.Empty, "No per-attempt initdb staging directory may remain after successful boot");
            Assert.That(await RunPgIsReadyAsync(bin, port).ConfigureAwait(false), Is.Zero, "pg_isready must report ready after EnsureDatabaseRunningAsync");
            Assert.That(await RunPgCtlStatusAsync(bin, dbDir).ConfigureAwait(false), Is.Zero, "pg_ctl status must report running");

            // Verify DatabaseConnectionLimits sizing and live PostgreSQL server settings.
            Assert.That(launcher.DatabaseMaxConnections, Is.EqualTo(DatabaseConnectionLimits.ServerMaxConnections));
            Assert.That(await QueryScalarAsync(bin, port, "postgres", "SHOW max_connections;").ConfigureAwait(false), Is.EqualTo("300"));
            Assert.That(await QueryScalarAsync(bin, port, "postgres", "SHOW max_prepared_transactions;").ConfigureAwait(false), Is.EqualTo("64"));
            Assert.That(DatabaseConnectionLimits.AllProgramsConnectionsFor(launcher.DatabaseMaxConnections!.Value), Is.EqualTo(216));
            Assert.That(
                DatabaseConnectionLimits.AllProgramsConnectionsFor(launcher.DatabaseMaxConnections.Value),
                Is.LessThanOrEqualTo(launcher.DatabaseMaxConnections.Value - DatabaseConnectionLimits.ReservedConnections - DatabaseConnectionLimits.MinimumHeadroom));
            Assert.That(DatabaseConnectionLimits.PoolSize(DatabaseConnectionLimits.MainPoolSize), Is.EqualTo(DatabaseConnectionLimits.MainPoolSize));

            // Create per-realm databases for s9, arena, and classic next to launcher-created hnmo.
            foreach (var realmDb in new[] { "hnmo_s9", "hnmo_arena", "hnmo_classic" })
            {
                await ExecSqlAsync(bin, port, "postgres", $"CREATE DATABASE \"{realmDb}\";").ConfigureAwait(false);
                Assert.That(GameLauncher.IsSafeDatabaseIdentifier(realmDb), Is.True);
            }

            var psql = Path.Combine(bin, ToolName("psql"));
            var discovered = await GameLauncher.DiscoverHnmoDatabasesAsync(psql, port, TestPassword, CancellationToken.None).ConfigureAwait(false);
            Assert.That(discovered, Is.EquivalentTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));

            // Seed per-realm state and exercise concurrent queries across all 4 databases.
            var realmSeeds = new (string Db, string Table, string Row)[]
            {
                ("hnmo", "s6_realm", "s6-live-ok"),
                ("hnmo_s9", "s9_realm", "s9-live-ok"),
                ("hnmo_arena", "arena_realm", "arena-live-ok"),
                ("hnmo_classic", "classic_realm", "classic-live-ok"),
            };

            await Task.WhenAll(realmSeeds.Select(seed => ExecSqlAsync(
                bin,
                port,
                seed.Db,
                $"CREATE TABLE {seed.Table} (id INT PRIMARY KEY, marker TEXT NOT NULL); INSERT INTO {seed.Table} (id, marker) VALUES (1, '{seed.Row}');"))).ConfigureAwait(false);

            var queryResults = await Task.WhenAll(realmSeeds.Select(seed =>
                QueryScalarAsync(bin, port, seed.Db, $"SELECT marker FROM {seed.Table} WHERE id = 1;"))).ConfigureAwait(false);
            Assert.That(queryResults, Is.EqualTo(new[] { "s6-live-ok", "s9-live-ok", "arena-live-ok", "classic-live-ok" }));

            var activeConnections = int.Parse(await QueryScalarAsync(bin, port, "postgres", "SELECT COUNT(*) FROM pg_stat_activity;").ConfigureAwait(false));
            Assert.That(activeConnections, Is.GreaterThan(0).And.LessThan(DatabaseConnectionLimits.ServerMaxConnections));

            await launcher.RunVacuumAnalyzeAsync(CancellationToken.None).ConfigureAwait(false);

            // Graceful shutdown via RequestShutdownStopAsync (StopDatabase "fast"): clean checkpoint + no orphan postgres.
            var shutdownOutcome = await launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(shutdownOutcome.Ok, Is.True, shutdownOutcome.Error);
            Assert.That(shutdownOutcome.DatabaseStopped, Is.True);
            Assert.That(shutdownOutcome.State, Is.EqualTo("done"));

            Assert.That(File.Exists(Path.Combine(dbDir, "postmaster.pid")), Is.False, "postmaster.pid must be removed after clean shutdown");
            Assert.That(await RunPgIsReadyAsync(bin, port).ConfigureAwait(false), Is.Not.Zero, "pg_isready must fail once stopped");
            Assert.That(await RunPgCtlStatusAsync(bin, dbDir).ConfigureAwait(false), Is.Not.Zero, "pg_ctl status must report stopped");
            Assert.That(WaitForProcessExit(firstPostmasterPid.Value, TimeSpan.FromSeconds(20)), Is.True, "PostgreSQL postmaster process must exit with zero orphans");

            var dbLog = await File.ReadAllTextAsync(Path.Combine(saveDir, "logs", "database.log")).ConfigureAwait(false);
            Assert.That(dbLog, Does.Contain("database system is shut down").IgnoreCase, "database.log must record clean shutdown checkpoint");

            var persistedShutdown = GameLauncher.TryReadLastShutdown(saveDir);
            Assert.That(persistedShutdown, Is.Not.Null);
            Assert.That(persistedShutdown!.Ok, Is.True);
            Assert.That(persistedShutdown.DatabaseStopped, Is.True);

            // Clean restart recovery on the SAME save directory: no re-initdb, all 4 DBs and committed rows intact.
            var launcher2 = NewRealPostgresLauncher(folder, bin, port);
            await launcher2.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            recoveredPostmasterPid = ReadPostmasterPid(dbDir);
            Assert.That(recoveredPostmasterPid, Is.GreaterThan(0).And.Not.EqualTo(firstPostmasterPid));
            Assert.That(await RunPgIsReadyAsync(bin, port).ConfigureAwait(false), Is.Zero);
            Assert.That(launcher2.DatabaseMaxConnections, Is.EqualTo(300));
            Assert.That(await QueryScalarAsync(bin, port, "postgres", "SHOW max_connections;").ConfigureAwait(false), Is.EqualTo("300"));
            Assert.That(await QueryScalarAsync(bin, port, "postgres", "SHOW max_prepared_transactions;").ConfigureAwait(false), Is.EqualTo("64"));

            var recoveredRows = await Task.WhenAll(realmSeeds.Select(seed =>
                QueryScalarAsync(bin, port, seed.Db, $"SELECT marker FROM {seed.Table} WHERE id = 1;"))).ConfigureAwait(false);
            Assert.That(recoveredRows, Is.EqualTo(new[] { "s6-live-ok", "s9-live-ok", "arena-live-ok", "classic-live-ok" }));

            var (stopOk, stopErr) = await launcher2.StopGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(stopOk, Is.True, stopErr);
            Assert.That(File.Exists(Path.Combine(dbDir, "postmaster.pid")), Is.False);
            Assert.That(WaitForProcessExit(recoveredPostmasterPid.Value, TimeSpan.FromSeconds(20)), Is.True, "Recovered postmaster must exit cleanly without orphans");
        }
        finally
        {
            StopPostgresBestEffort(bin, dbDir, firstPostmasterPid, recoveredPostmasterPid);
            DeleteTempFolder(folder);
        }
    }

    [Test]
    public async Task RealPostgres_MultiRealmLifecycle_KeepsPostgresAliveAcrossRealmRestartAndStopsCleanlyAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-realms");
        var (connectPort, adminPort, dbPort, webPort) = ReservePortGroup();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);

        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = dbPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
        });

        var eventsPath = Path.Combine(folder, "server-events.log");
        var behaviorPath = Path.Combine(serverDir, "stub-behavior.txt");
        File.WriteAllText(
            Path.Combine(serverDir, "stub-config.txt"),
            $"{eventsPath}\n{adminPort}\n{connectPort}\n{Path.Combine(dbDir, "postmaster.pid")}\n{behaviorPath}\n");
        CompileStubServer(serverDir);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = bin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            HostSetupToken = "pg-realm-token-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            SeasonNineDataAvailable = true,
        };

        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        int? pgPid = null;
        try
        {
            var launcher = new GameLauncher(options, webDir, new StubLifetime(), new TimedLogger())
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var (startedOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedOk, Is.True, startErr);

            pgPid = ReadPostmasterPid(dbDir);
            Assert.That(await RunPgIsReadyAsync(bin, dbPort).ConfigureAwait(false), Is.Zero);
            var psql = Path.Combine(bin, ToolName("psql"));
            Assert.That(
                await GameLauncher.DiscoverHnmoDatabasesAsync(psql, dbPort, TestPassword, CancellationToken.None).ConfigureAwait(false),
                Is.EquivalentTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena" }),
                "Multi-realm StartGameDetailedAsync must automatically initialize hnmo, hnmo_s9, and hnmo_arena");
            await ExecSqlAsync(bin, dbPort, "postgres", "CREATE DATABASE \"hnmo_classic\";").ConfigureAwait(false);

            var s6Pid = ReadPidFile(saveDir, "server.pid");
            var s9PidBefore = ReadPidFile(saveDir, "server-s9.pid");
            var arenaPid = ReadPidFile(saveDir, "server-arena.pid");

            // Single-realm restart of S9 keeps real PostgreSQL, S6, and Arena alive.
            var (s9RestartOk, s9RestartErr) = await launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None).ConfigureAwait(false);
            Assert.That(s9RestartOk, Is.True, s9RestartErr);
            Assert.That(ReadPostmasterPid(dbDir), Is.EqualTo(pgPid.Value), "Single-realm restart must never restart PostgreSQL");
            Assert.That(await RunPgIsReadyAsync(bin, dbPort).ConfigureAwait(false), Is.Zero);
            Assert.That(ReadPidFile(saveDir, "server.pid"), Is.EqualTo(s6Pid));
            Assert.That(ReadPidFile(saveDir, "server-arena.pid"), Is.EqualTo(arenaPid));
            Assert.That(ReadPidFile(saveDir, "server-s9.pid"), Is.Not.EqualTo(s9PidBefore));

            Assert.That(
                await GameLauncher.DiscoverHnmoDatabasesAsync(psql, dbPort, TestPassword, CancellationToken.None).ConfigureAwait(false),
                Is.EquivalentTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));

            // StopAsync shuts down all realms gracefully BEFORE stopping real PostgreSQL.
            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(File.Exists(Path.Combine(saveDir, "server.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(saveDir, "server-s9.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(saveDir, "server-arena.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(dbDir, "postmaster.pid")), Is.False);
            Assert.That(WaitForProcessExit(pgPid.Value, TimeSpan.FromSeconds(20)), Is.True);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            KillPidFilesBestEffort(saveDir);
            StopPostgresBestEffort(bin, dbDir, pgPid);
            DeleteTempFolder(folder);
        }
    }

    [Test]
    public async Task RealPostgres_StartOneSeasonThenSwitchAllOnInSetup_PreparesDbAndGrantsBeforeStartAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-i524");
        var (connectPort, adminPort, dbPort, webPort) = ReservePortGroup();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);

        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = dbPort,
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });

        var eventsPath = Path.Combine(folder, "server-events.log");
        var behaviorPath = Path.Combine(serverDir, "stub-behavior.txt");
        File.WriteAllText(
            Path.Combine(serverDir, "stub-config.txt"),
            $"{eventsPath}\n{adminPort}\n{connectPort}\n{Path.Combine(dbDir, "postmaster.pid")}\n{behaviorPath}\n");
        CompileStubServer(serverDir);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = bin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            HostSetupToken = "pg-i524-token-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
            SeasonNineDataAvailable = true,
        };

        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        int? pgPid = null;
        try
        {
            var launcher = new GameLauncher(options, webDir, new StubLifetime(), new TimedLogger())
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var (startedOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedOk, Is.True, startErr);
            pgPid = ReadPostmasterPid(dbDir);

            // Switch on S9, Arena, and Classic all at the same time in setup.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = connectPort,
                AdminPort = adminPort,
                DatabasePort = dbPort,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            var syncOutcome = await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(syncOutcome.Started, Is.EqualTo(3));

            var psql = Path.Combine(bin, ToolName("psql"));
            Assert.That(
                await GameLauncher.DiscoverHnmoDatabasesAsync(psql, dbPort, TestPassword, CancellationToken.None).ConfigureAwait(false),
                Is.EquivalentTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));

            Assert.That(SeasonDatabaseLoginStore.TryLoad(saveDir, out var passwords), Is.True);
            foreach (var pair in new[]
            {
                ("hnmo", SeasonDatabaseLogins.SeasonSixRoleFor(saveDir)),
                ("hnmo_s9", SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.SeasonNine, isSharedHost: false, saveDir)),
                ("hnmo_arena", SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Arena, isSharedHost: false, saveDir)),
                ("hnmo_classic", SeasonDatabaseLogins.RoleFor(HnmoSeasonInstance.Classic, isSharedHost: false, saveDir)),
            })
            {
                Assert.That(passwords!.TryGetValue(pair.Item2, out var pw), Is.True, $"Missing role {pair.Item2}");
                await using var conn = new Npgsql.NpgsqlConnection($"Host=127.0.0.1;Port={dbPort};Username={pair.Item2};Password={pw};Database={pair.Item1};Pooling=false");
                await conn.OpenAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT 1;";
                Assert.That(Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(1));
            }

            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            KillPidFilesBestEffort(saveDir);
            StopPostgresBestEffort(bin, dbDir, pgPid);
            DeleteTempFolder(folder);
        }
    }

    [Test]
    public async Task ConcurrentStartRestartSyncAndControlEndpoints_SerializeCleanlyWithoutStaleLocksOrOrphansAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s9:delay:150\narena:delay:120");
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        var prevWaitWindow = GameLauncher.EndpointWaitWindow;
        GameLauncher.WebReadyTimeout = TimeSpan.FromMilliseconds(500);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromMilliseconds(150);
        try
        {
            var launcher = env.CreateLauncher(CreateReadiness());
            await using var host = await StartControlHostAsync(launcher, env).ConfigureAwait(false);

            // Launch overlapping start/restart/sync/per-realm API and direct GameLauncher calls simultaneously.
            var startTask = launcher.StartGameDetailedAsync(CancellationToken.None);
            var syncTask = launcher.SyncSecondaryProgramsAsync(CancellationToken.None);
            var s9StartTask = launcher.StartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var s9RestartTask = launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var arenaRestartTask = launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.Arena, CancellationToken.None);
            var restartAllTask = launcher.RestartGameDetailedAsync(CancellationToken.None);

            var httpTasks = new[]
            {
                host.Client.PostAsync("/api/control/realms/s9/restart", null),
                host.Client.PostAsync("/api/control/realms/s9/start", null),
                host.Client.PostAsync("/api/control/realms/arena/restart", null),
                host.Client.PostAsync("/api/control/realms/s6/restart", null),
                host.Client.PostAsync("/api/control/seasons/sync", null),
                host.Client.PostAsync("/api/control/restart", null),
            };

            await Task.WhenAll(startTask, syncTask, s9StartTask, s9RestartTask, arenaRestartTask, restartAllTask).ConfigureAwait(false);
            var httpResponses = await Task.WhenAll(httpTasks).ConfigureAwait(false);

            var polledOpResults = new List<(string State, bool Ok)>();
            foreach (var resp in httpResponses)
            {
                using (resp)
                {
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    if (resp.StatusCode == HttpStatusCode.Accepted)
                    {
                        var opId = GetString(doc.RootElement, "operationId");
                        Assert.That(opId, Is.Not.Null.And.Not.Empty, body);
                        Assert.That(GetBool(doc.RootElement, "ok"), Is.False, $"202 accepted must never claim ok:true: {body}");
                        using var terminal = await PollOperationTerminalAsync(host.Client, opId!).ConfigureAwait(false);
                        var state = GetString(terminal.RootElement, "state") ?? string.Empty;
                        var ok = GetBool(terminal.RootElement, "ok");
                        Assert.That(state, Is.EqualTo("done").Or.EqualTo("failed"));
                        Assert.That(ok, Is.EqualTo(state == "done"), terminal.RootElement.ToString());
                        polledOpResults.Add((state, ok));
                    }
                    else if (doc.RootElement.TryGetProperty("state", out _))
                    {
                        var state = GetString(doc.RootElement, "state") ?? string.Empty;
                        var ok = GetBool(doc.RootElement, "ok");
                        Assert.That(state, Is.EqualTo("done").Or.EqualTo("failed"));
                        Assert.That(ok, Is.EqualTo(state == "done"), body);
                        polledOpResults.Add((state, ok));
                    }
                    else
                    {
                        Assert.That((int)resp.StatusCode, Is.EqualTo(200), body);
                    }
                }
            }

            Assert.That(polledOpResults, Is.Not.Empty);

            // Confirm zero stale locks: a sequential restart-all + stop-all acquires _lifecycleLock and succeeds cleanly.
            var (postStormRestartOk, postStormRestartErr) = await launcher.RestartGameDetailedAsync(CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            Assert.That(postStormRestartOk, Is.True, $"Post-storm RestartGameDetailedAsync failed (stale lock?): {postStormRestartErr}");

            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ArenaConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);

            var (stopOk, stopErr) = await launcher.StopGameDetailedAsync(CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            Assert.That(stopOk, Is.True, stopErr);
            Assert.That(launcher.AnyRealmProcessRunning(), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.False);
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.False);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            GameLauncher.EndpointWaitWindow = prevWaitWindow;
        }
    }

    [Test]
    public async Task ConcurrentStartRestartAndStopAsyncStorm_TerminatesCleanlyWithZeroOrphansAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "s6:delay:300\ns9:delay:300\narena:delay:300");
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var launcher = env.CreateLauncher(CreateReadiness());
            var startTask = launcher.StartGameDetailedAsync(CancellationToken.None);
            await Task.Delay(75).ConfigureAwait(false);

            var s9RestartTask = launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None);
            var syncTask = launcher.SyncSecondaryProgramsAsync(CancellationToken.None);
            var stopTask1 = launcher.StopAsync(CancellationToken.None);
            var stopTask2 = launcher.RequestShutdownStopAsync(CancellationToken.None);

            await Task.WhenAll(startTask, s9RestartTask, syncTask, stopTask1, stopTask2)
                .WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);

            var finalShutdown = await stopTask2.ConfigureAwait(false);
            Assert.That(finalShutdown.AllRealmsExited, Is.True);
            Assert.That(finalShutdown.DatabaseStopped, Is.True);
            Assert.That(launcher.AnyRealmProcessRunning(), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.False);
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.False);
            Assert.That(launcher.LastShutdown, Is.Not.Null);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task FourRealmPerProcessAndResourceIsolation_RealStubHarnessAndClassicBoundaryAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        var prevGracefulSave = GameLauncher.GracefulSaveTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        GameLauncher.GracefulSaveTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var readiness = CreateReadiness();
            var launcher = env.CreateLauncher(readiness);
            await using var host = await StartControlHostAsync(launcher, env).ConfigureAwait(false);

            var (startedOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedOk, Is.True, startErr);

            // Distinct per-realm PID files, ports, logs, and allowlisted databases across s6, s9, arena, and classic.
            var s6Pid = ReadPidFile(env.SaveDir, "server.pid");
            var s9Pid = ReadPidFile(env.SaveDir, "server-s9.pid");
            var arenaPid = ReadPidFile(env.SaveDir, "server-arena.pid");
            Assert.That(new[] { s6Pid, s9Pid, arenaPid }.Distinct().Count(), Is.EqualTo(3), "Each running realm must own a separate OS process");

            Assert.That(File.Exists(Path.Combine(env.SaveDir, "logs", "server.log")), Is.True);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "logs", "server-s9.log")), Is.True);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "logs", "server-arena.log")), Is.True);

            Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo"), Is.True);
            Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo_s9"), Is.True);
            Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo_arena"), Is.True);
            Assert.That(GameLauncher.IsSafeDatabaseIdentifier("hnmo_classic"), Is.True);
            Assert.That(GameLauncher.SeasonDatabaseName(HnmoSeasonInstance.SeasonSix), Is.EqualTo("hnmo"));
            Assert.That(GameLauncher.SeasonDatabaseName(HnmoSeasonInstance.SeasonNine), Is.EqualTo("hnmo_s9"));
            Assert.That(GameLauncher.SeasonDatabaseName(HnmoSeasonInstance.Arena), Is.EqualTo("hnmo_arena"));

            // Register all 4 realms in RelayRouting catalog and verify independent endpoint routing + Classic profile separation.
            var classicConnectPort = env.ConnectPort + 300;
            var catalog = RelayRoutingTests.Catalog(
                RelayRoutingTests.Snapshot(HnmoSeasonInstance.SeasonSix, 10_000, RelayRoutingTests.Endpoint("ConnectServer", env.ConnectPort, env.ConnectPort, env.ConnectPort + 10_000)),
                RelayRoutingTests.Snapshot(HnmoSeasonInstance.SeasonNine, 10_000, RelayRoutingTests.Endpoint("ConnectServer", env.S9ConnectPort, env.S9ConnectPort, env.S9ConnectPort + 10_000)),
                RelayRoutingTests.Snapshot(HnmoSeasonInstance.Arena, 10_000, RelayRoutingTests.Endpoint("ConnectServer", env.ArenaConnectPort, env.ArenaConnectPort, env.ArenaConnectPort + 10_000)),
                RelayRoutingTests.Snapshot("classic", 10_000, RelayRoutingTests.Endpoint("ConnectServer", classicConnectPort, classicConnectPort, classicConnectPort + 10_000)));
            var offset = new ProxyHeader.OffsetSetting(10_000, null);
            bool NoRefuse(int _) => false;

            Assert.That(RelayRouting.Decide(IPAddress.Loopback, env.ConnectPort, true, true, offset, catalog, NoRefuse).Realm, Is.EqualTo("s6"));
            Assert.That(RelayRouting.Decide(IPAddress.Loopback, env.S9ConnectPort, true, true, offset, catalog, NoRefuse).Realm, Is.EqualTo("s9"));
            Assert.That(RelayRouting.Decide(IPAddress.Loopback, env.ArenaConnectPort, true, true, offset, catalog, NoRefuse).Realm, Is.EqualTo("arena"));
            Assert.That(RelayRouting.Decide(IPAddress.Loopback, classicConnectPort, true, true, offset, catalog, NoRefuse).Realm, Is.EqualTo("classic"));

            var portsJson = await host.Client.GetStringAsync("/api/control/ports").ConfigureAwait(false);
            Assert.That(portsJson, Does.Contain(env.ConnectPort.ToString()));
            Assert.That(portsJson, Does.Contain(env.S9ConnectPort.ToString()));
            Assert.That(portsJson, Does.Contain(env.ArenaConnectPort.ToString()));
            Assert.That(portsJson, Does.Not.Contain("44405"));

            // Disabled canonical "classic" refuses cleanly (400 seasonDisabled), and unregistered unknown realm fails closed (400 unknownRealm), without affecting s6/s9/arena.
            using (var classicResp = await host.Client.PostAsync("/api/control/realms/classic/start", null).ConfigureAwait(false))
            {
                Assert.That((int)classicResp.StatusCode, Is.EqualTo(400));
                Assert.That(await classicResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("seasonDisabled"));
            }

            using (var unknownResp = await host.Client.PostAsync("/api/control/realms/unknown-realm/start", null).ConfigureAwait(false))
            {
                Assert.That((int)unknownResp.StatusCode, Is.EqualTo(400));
                Assert.That(await unknownResp.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("unknownRealm"));
            }

            Assert.That(ReadPidFile(env.SaveDir, "server.pid"), Is.EqualTo(s6Pid));
            Assert.That(ReadPidFile(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9Pid));
            Assert.That(ReadPidFile(env.SaveDir, "server-arena.pid"), Is.EqualTo(arenaPid));

            // Disable Arena via live HostSettings + SyncSecondaryProgramsAsync: Arena stops while S6 and S9 keep exact PIDs.
            var liveSettings = HostSettingsStore.TryLoad(env.Options.SettingsFilePath!)!;
            liveSettings.ArenaEnabled = false;
            HostSettingsStore.Save(env.Options.SettingsFilePath!, liveSettings);
            var (syncStarted, syncStopped) = await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(syncStarted, Is.Zero);
            Assert.That(syncStopped, Is.EqualTo(1));
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.False);
            Assert.That(ReadPidFile(env.SaveDir, "server.pid"), Is.EqualTo(s6Pid));
            Assert.That(ReadPidFile(env.SaveDir, "server-s9.pid"), Is.EqualTo(s9Pid));

            // Re-enable Arena and simulate S9 save-fail during restart: S9 fails truthfully, S6 and Arena remain untouched!
            liveSettings.ArenaEnabled = true;
            HostSettingsStore.Save(env.Options.SettingsFilePath!, liveSettings);
            await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            var arenaPid2 = ReadPidFile(env.SaveDir, "server-arena.pid");

            File.WriteAllText(env.BehaviorPath, "s9:save-fail");
            var (s9FailOk, s9FailErr) = await launcher.RestartRealmDetailedAsync(HnmoSeasonInstance.SeasonNine, CancellationToken.None).ConfigureAwait(false);
            Assert.That(s9FailOk, Is.False);
            Assert.That(s9FailErr, Does.Contain("save-players").Or.Contain("500"));
            Assert.That(ReadPidFile(env.SaveDir, "server.pid"), Is.EqualTo(s6Pid));
            Assert.That(ReadPidFile(env.SaveDir, "server-arena.pid"), Is.EqualTo(arenaPid2));
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ArenaConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);

            // Check RealmStatusSnapshots reflects independent states across realms.
            var snapshots = launcher.RealmStatusSnapshots().Select(x => JsonSerializer.SerializeToElement(x)).ToList();
            var s6Snap = snapshots.Single(s => s.GetProperty("season").GetString() == "s6");
            var s9Snap = snapshots.Single(s => s.GetProperty("season").GetString() == "s9");
            var arenaSnap = snapshots.Single(s => s.GetProperty("season").GetString() == "arena");
            Assert.That(s6Snap.GetProperty("running").GetBoolean(), Is.True);
            Assert.That(arenaSnap.GetProperty("running").GetBoolean(), Is.True);
            Assert.That(s9Snap.GetProperty("running").GetBoolean(), Is.False);
            Assert.That(s9Snap.GetProperty("state").GetString(), Is.EqualTo("failed"));

            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            GameLauncher.GracefulSaveTimeout = prevGracefulSave;
        }
    }

    [Test]
    public void ColdBootTimeoutDefaults_AllowSlowMultiRealmBootAtOrAbove600Seconds()
    {
        Assert.That(GameLauncher.DatabaseStartTimeout, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(10)));
        Assert.That(GameLauncher.SecondaryStartTimeout, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(10)));
        Assert.That(GameLauncher.WebReadyTimeout, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(10)));
    }

    [Test]
    public async Task StopDuringActiveBoot_StubHarness_CleansInitdbPostgresAndRealmsWithoutCorruptionOrLockWedgeAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true, behaviorLine: "initdb:delay:5000", createDatabaseVersion: false);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        try
        {
            var launcher = env.CreateLauncher(CreateReadiness());

            // Phase A: Cancel mid-initdb before PG_VERSION is written; staging cluster folder must be cleaned and target left absent.
            var initBootTask = launcher.StartGameDetailedAsync(CancellationToken.None);
            var initStarted = await WaitUntilAsync(
                () => launcher.IsLaunching
                    && Directory.GetDirectories(env.SaveDir, "database.init-*")
                        .Any(dir => File.Exists(Path.Combine(dir, "initdb-started.flag"))),
                TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            Assert.That(initStarted, Is.True, "initdb must start booting in its per-attempt staging folder before stop triggers");

            var initStop = await launcher.RequestShutdownStopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            var (initBootOk, initBootErr) = await initBootTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            Assert.That(initBootOk, Is.False);
            Assert.That(initStop.DatabaseStopped, Is.True, initStop.SummaryEn);
            Assert.That(initStop.AllRealmsExited, Is.True, initStop.SummaryEn);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "database", "PG_VERSION")), Is.False);
            Assert.That(Directory.Exists(Path.Combine(env.SaveDir, "database")), Is.False, "Incomplete database directory must not exist after interrupted initdb");
            Assert.That(Directory.GetDirectories(env.SaveDir, "database.init-*"), Is.Empty, "Per-attempt initdb staging directories must be cleaned up after abort");

            // Phase B: Re-boot cleanly, then cancel mid-server-boot while S6 & S9 processes are actively starting.
            File.WriteAllText(env.BehaviorPath, "s6:delay:5000\ns9:delay:5000");
            var bootTask = launcher.StartGameDetailedAsync(CancellationToken.None);
            var serverBooting = await WaitUntilAsync(() => launcher.IsLaunching && File.Exists(Path.Combine(env.SaveDir, "server.pid")), TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            Assert.That(serverBooting, Is.True, "Primary server process must be booting before mid-boot stop triggers");

            var midBootStop = await launcher.RequestShutdownStopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            var (midBootOk, _) = await bootTask.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            Assert.That(midBootOk, Is.False, $"Cancelled boot must not claim ready: {initBootErr}");
            Assert.That(midBootStop.AllRealmsExited, Is.True, midBootStop.SummaryEn);
            Assert.That(midBootStop.DatabaseStopped, Is.True, midBootStop.SummaryEn);
            Assert.That(launcher.AnyRealmProcessRunning(), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.False);
            Assert.That(File.Exists(env.PgRunningFlagPath), Is.False);
            Assert.That(launcher.Stage, Is.Not.EqualTo(StartupStage.Failed));

            // Phase C: Clear delays and recover with a full 3-realm start on the same save folder.
            File.WriteAllText(env.BehaviorPath, string.Empty);
            var (recoveredOk, recoveredErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            Assert.That(recoveredOk, Is.True, $"Subsequent start after stop-during-boot failed: {recoveredErr}");
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "database", "PG_VERSION")), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.S9ConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(env.ArenaConnectPort, CancellationToken.None).ConfigureAwait(false), Is.True);

            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(launcher.AnyRealmProcessRunning(), Is.False);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
        }
    }

    [Test]
    public async Task RealPostgres_StopDuringActiveBoot_CleansPostgresAndRecoversCleanlyOnRestartAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-stop-boot");
        var (connectPort, adminPort, dbPort, webPort) = ReservePortGroup();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);

        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = dbPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
        });

        var eventsPath = Path.Combine(folder, "server-events.log");
        var behaviorPath = Path.Combine(serverDir, "stub-behavior.txt");
        File.WriteAllText(behaviorPath, "s6:delay:8000");
        File.WriteAllText(
            Path.Combine(serverDir, "stub-config.txt"),
            $"{eventsPath}\n{adminPort}\n{connectPort}\n{Path.Combine(dbDir, "postmaster.pid")}\n{behaviorPath}\n");
        CompileStubServer(serverDir);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = bin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            HostSetupToken = "pg-stop-boot-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            SeasonNineDataAvailable = true,
        };

        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        int? firstPgPid = null;
        int? secondPgPid = null;
        try
        {
            var launcher = new GameLauncher(options, webDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var bootTask = launcher.StartGameDetailedAsync(CancellationToken.None);

            // Wait until real PostgreSQL finished initdb/start AND S6 server process is actively booting.
            var midBootReached = await WaitUntilAsync(
                () => launcher.IsLaunching
                    && File.Exists(Path.Combine(dbDir, "postmaster.pid"))
                    && File.Exists(Path.Combine(saveDir, "server.pid")),
                TimeSpan.FromSeconds(120)).ConfigureAwait(false);
            Assert.That(midBootReached, Is.True, "Timed out waiting for real PostgreSQL + booting S6 PID");

            firstPgPid = ReadPostmasterPid(dbDir);
            var stopOutcome = await launcher.RequestShutdownStopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(120)).ConfigureAwait(false);
            var (bootOk, _) = await bootTask.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

            Assert.That(bootOk, Is.False);
            Assert.That(stopOutcome.AllRealmsExited, Is.True, stopOutcome.SummaryEn);
            Assert.That(stopOutcome.DatabaseStopped, Is.True, stopOutcome.SummaryEn);
            Assert.That(File.Exists(Path.Combine(saveDir, "server.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(saveDir, "server-s9.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(saveDir, "server-arena.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(dbDir, "postmaster.pid")), Is.False);
            Assert.That(WaitForProcessExit(firstPgPid.Value, TimeSpan.FromSeconds(20)), Is.True, "Real PostgreSQL must exit cleanly without orphans on mid-boot stop");
            Assert.That(await RunPgIsReadyAsync(bin, dbPort).ConfigureAwait(false), Is.Not.Zero);

            // Clear delay and verify clean recovery on subsequent multi-realm boot using the same cluster.
            File.WriteAllText(behaviorPath, string.Empty);
            var (restartOk, restartErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(120)).ConfigureAwait(false);
            Assert.That(restartOk, Is.True, $"Post-stop-during-boot restart failed: {restartErr}");

            secondPgPid = ReadPostmasterPid(dbDir);
            Assert.That(await RunPgIsReadyAsync(bin, dbPort).ConfigureAwait(false), Is.Zero);
            Assert.That(await GameLauncher.IsPortOpenAsync(connectPort, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(connectPort + HnmoSeasonInstance.SeasonNinePortOffset, CancellationToken.None).ConfigureAwait(false), Is.True);
            Assert.That(await GameLauncher.IsPortOpenAsync(connectPort + HnmoSeasonInstance.ArenaPortOffset, CancellationToken.None).ConfigureAwait(false), Is.True);

            var psql = Path.Combine(bin, ToolName("psql"));
            Assert.That(
                await GameLauncher.DiscoverHnmoDatabasesAsync(psql, dbPort, TestPassword, CancellationToken.None).ConfigureAwait(false),
                Is.EquivalentTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena" }));
            Assert.That(await QueryScalarAsync(bin, dbPort, "hnmo", "SELECT 1;").ConfigureAwait(false), Is.EqualTo("1"));

            await launcher.StopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(File.Exists(Path.Combine(dbDir, "postmaster.pid")), Is.False);
            Assert.That(WaitForProcessExit(secondPgPid.Value, TimeSpan.FromSeconds(20)), Is.True);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            KillPidFilesBestEffort(saveDir);
            StopPostgresBestEffort(bin, dbDir, firstPgPid, secondPgPid);
            DeleteTempFolder(folder);
        }
    }

    [Test]
    public async Task RealPostgres_PreExistingNonEmptyDatabaseWithoutPgVersion_PreservesFilesUntouchedAndFailsWithBilingualErrorAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("pg-keep");
        var (connectPort, _, dbPort, webPort) = ReservePortGroup();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var nestedDir = Path.Combine(dbDir, "nested");
        var serverDir = Path.Combine(folder, "server");
        var webDir = Path.Combine(folder, "web");
        Directory.CreateDirectory(nestedDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);

        var fileBytes = new byte[] { 0x48, 0x4E, 0x4D, 0x4F, 0x00, 0x10, 0x80, 0xFF };
        var markerFile = Path.Combine(dbDir, "preexisting.dat");
        var nestedFile = Path.Combine(nestedDir, "keep.txt");
        const string nestedText = "pre-existing user or damaged cluster file";
        await File.WriteAllBytesAsync(markerFile, fileBytes).ConfigureAwait(false);
        await File.WriteAllTextAsync(nestedFile, nestedText).ConfigureAwait(false);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = bin,
            ServerPath = serverDir,
            SavePath = saveDir,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            WebPort = webPort,
            ConnectServerPort = connectPort,
        };

        try
        {
            var launcher = new GameLauncher(options, webDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            var (ok, error) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(ok, Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(error, Does.Contain(dbDir));
            Assert.That(error, Does.Contain("PG_VERSION"));
            Assert.That(error, Does.Contain("preserved untouched").IgnoreCase);
            Assert.That(error, Does.Contain("giữ nguyên").IgnoreCase);

            var ensureEx = Assert.ThrowsAsync<InvalidOperationException>(
                () => launcher.EnsureDatabaseRunningAsync(CancellationToken.None));
            Assert.That(ensureEx!.Message, Does.Contain(dbDir));
            Assert.That(ensureEx.Message, Does.Contain("preserved untouched").IgnoreCase);
            Assert.That(ensureEx.Message, Does.Contain("giữ nguyên").IgnoreCase);

            Assert.That(Directory.Exists(dbDir), Is.True);
            Assert.That(File.Exists(Path.Combine(dbDir, "PG_VERSION")), Is.False);
            Assert.That(await File.ReadAllBytesAsync(markerFile).ConfigureAwait(false), Is.EqualTo(fileBytes));
            Assert.That(await File.ReadAllTextAsync(nestedFile).ConfigureAwait(false), Is.EqualTo(nestedText));
            Assert.That(Directory.GetDirectories(saveDir, "database.init-*"), Is.Empty);
        }
        finally
        {
            StopPostgresBestEffort(bin, dbDir);
            DeleteTempFolder(folder);
        }
    }

    [Test]
    public async Task RealPostgres_CancelledInitdb_MissingAndEmptyTarget_LeavesTargetCleanZeroStagingAndRecoversAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("pg-abrt");
        var port = FreeEphemeralPort();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(Path.Combine(folder, "server"));

        try
        {
            // Phase 1: Cancel mid-real-initdb when <save>/database does not exist -> target stays absent, zero staging folders remain.
            var launcher = NewRealPostgresLauncher(folder, bin, port);
            using (var ctsMissing = new CancellationTokenSource())
            {
                var initTask = launcher.EnsureDatabaseRunningAsync(ctsMissing.Token);
                var stagingDetected = await WaitForActiveStagingWriteAsync(saveDir, initTask, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                Assert.That(stagingDetected, Is.True, "Real initdb did not start writing to staging folder in time");
                ctsMissing.Cancel();

                Assert.CatchAsync<OperationCanceledException>(async () => await initTask.ConfigureAwait(false));
            }

            Assert.That(Directory.Exists(dbDir), Is.False, "Target database directory must remain absent when missing before cancelled initdb");
            Assert.That(Directory.GetDirectories(saveDir, "database.init-*"), Is.Empty, "Per-attempt staging folder must be cleaned up after cancellation");

            // Phase 2: Pre-existing empty <save>/database -> cancel mid-real-initdb -> target remains empty, zero staging folders remain.
            Directory.CreateDirectory(dbDir);
            using (var ctsEmpty = new CancellationTokenSource())
            {
                var initTask = launcher.EnsureDatabaseRunningAsync(ctsEmpty.Token);
                var stagingDetected = await WaitForActiveStagingWriteAsync(saveDir, initTask, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                Assert.That(stagingDetected, Is.True, "Real initdb did not start writing to staging folder for empty target test");
                ctsEmpty.Cancel();

                Assert.CatchAsync<OperationCanceledException>(async () => await initTask.ConfigureAwait(false));
            }

            Assert.That(Directory.Exists(dbDir), Is.True, "Pre-existing empty database directory should remain present when initdb aborts");
            Assert.That(Directory.EnumerateFileSystemEntries(dbDir), Is.Empty, "Pre-existing empty database directory must remain empty after cancelled initdb");
            Assert.That(Directory.GetDirectories(saveDir, "database.init-*"), Is.Empty, "Per-attempt staging folder must be cleaned up after second cancellation");

            // Phase 3: Subsequent boot on the same folder completes staging -> atomic move -> normal PostgreSQL start cleanly.
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            var pgPid = ReadPostmasterPid(dbDir);
            Assert.That(File.Exists(Path.Combine(dbDir, "PG_VERSION")), Is.True);
            Assert.That(Directory.GetDirectories(saveDir, "database.init-*"), Is.Empty);
            Assert.That(await RunPgIsReadyAsync(bin, port).ConfigureAwait(false), Is.Zero);
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT 1;").ConfigureAwait(false), Is.EqualTo("1"));

            var stop = await launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(stop.Ok, Is.True, stop.Error);
            Assert.That(stop.DatabaseStopped, Is.True);
            Assert.That(File.Exists(Path.Combine(dbDir, "postmaster.pid")), Is.False);
            Assert.That(WaitForProcessExit(pgPid, TimeSpan.FromSeconds(20)), Is.True);
        }
        finally
        {
            StopPostgresBestEffort(bin, dbDir);
            DeleteTempFolder(folder);
        }
    }

    [Test]
    public async Task InProgressRestoreManifest_BlocksAutoLaunchStartAndRestartAcrossAllRealmsAsync()
    {
        using var env = CreateStubMultiRealmEnv(s9DataAvailable: true);
        var prevWebReady = GameLauncher.WebReadyTimeout;
        var prevGraceful = GameLauncher.GracefulStopTimeout;
        var prevWaitWindow = GameLauncher.EndpointWaitWindow;
        GameLauncher.WebReadyTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.GracefulStopTimeout = TimeSpan.FromSeconds(3);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromMilliseconds(200);
        try
        {
            var snapshotsRoot = Path.Combine(env.SaveDir, "restore-snapshots");
            var runId = "20261217T121500000Z-crashblock";
            var runDir = Path.Combine(snapshotsRoot, runId);
            Directory.CreateDirectory(Path.Combine(runDir, "save"));
            await File.WriteAllTextAsync(Path.Combine(runDir, "save", "hnmo-state.json"), "{\"before\":\"crash\"}").ConfigureAwait(false);
            await File.WriteAllTextAsync(
                Path.Combine(runDir, "snapshot-manifest.json"),
                JsonSerializer.Serialize(new RestoreSnapshotManifest
                {
                    RunId = runId,
                    State = "in-progress",
                    CreatedUtc = DateTimeOffset.UtcNow,
                    HasSaveFiles = true,
                    Databases = [],
                    PreExistingDatabases = [],
                    TargetDatabases = [],
                })).ConfigureAwait(false);

            var launcher = env.CreateLauncher(CreateReadiness());
            await using var host = await StartControlHostAsync(launcher, env).ConfigureAwait(false);

            // Auto-launch at StartAsync must block cleanly without spawning any realm process.
            await launcher.StartAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(launcher.AnyRealmProcessRunning(), Is.False, "In-progress restore manifest must block StartAsync auto-launch");
            Assert.That(launcher.DownReason, Is.EqualTo("pending-restore"));
            Assert.That(launcher.LastError, Does.Contain(runId));
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.False);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.False);

            // Status must expose the pending snapshot for Control UI / Admin Panel Rollback or Discard recovery.
            var status = await host.Client.GetFromJsonAsync<JsonElement>("/api/control/status").ConfigureAwait(false);
            var snaps = status.GetProperty("restoreSnapshots");
            Assert.That(snaps.GetArrayLength(), Is.EqualTo(1));
            Assert.That(snaps[0].GetProperty("id").GetString(), Is.EqualTo(runId));

            // All start/restart endpoints across s6, s9, and arena must refuse with 409.
            string[] blockedRoutes =
            [
                "/api/control/start",
                "/api/control/restart",
                "/api/control/realms/s6/start",
                "/api/control/realms/s9/start",
                "/api/control/realms/arena/start",
                "/api/control/realms/s6/restart",
                "/api/control/realms/s9/restart",
                "/api/control/realms/arena/restart",
            ];
            foreach (var route in blockedRoutes)
            {
                using var resp = await host.Client.PostAsync(route, null).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That((int)resp.StatusCode, Is.EqualTo(409), $"Expected 409 on {route} while in-progress restore exists; got {(int)resp.StatusCode}: {body}");
                Assert.That(launcher.AnyRealmProcessRunning(), Is.False, $"No realm may start via {route}");
            }

            var (startedSecondary, _) = await launcher.SyncSecondaryProgramsAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startedSecondary, Is.Zero, "SyncSecondaryProgramsAsync must not launch s9/arena while restore is interrupted");
            Assert.That(launcher.AnyRealmProcessRunning(), Is.False);

            // Once discarded, all realms start normally.
            using var discardResp = await host.Client.PostAsJsonAsync("/api/control/restore-snapshots/discard", new { snapshotId = runId, confirm = true }).ConfigureAwait(false);
            Assert.That((int)discardResp.StatusCode, Is.EqualTo(200), await discardResp.Content.ReadAsStringAsync().ConfigureAwait(false));

            var (startOk, startErr) = await launcher.StartGameDetailedAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(startOk, Is.True, startErr);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server.pid")), Is.True);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-s9.pid")), Is.True);
            Assert.That(File.Exists(Path.Combine(env.SaveDir, "server-arena.pid")), Is.True);
        }
        finally
        {
            GameLauncher.WebReadyTimeout = prevWebReady;
            GameLauncher.GracefulStopTimeout = prevGraceful;
            GameLauncher.EndpointWaitWindow = prevWaitWindow;
        }
    }

    [Test]
    public async Task RealPostgres_UnfinishedSnapshotWithoutManifestAndInProgressBlockingAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-snap-guard");
        var port = FreeEphemeralPort();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(Path.Combine(folder, "server"));

        try
        {
            var launcher = NewRealPostgresLauncher(folder, bin, port);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo", "CREATE TABLE IF NOT EXISTS snap_guard(val text); INSERT INTO snap_guard(val) VALUES ('live-row');").ConfigureAwait(false);

            await File.WriteAllTextAsync(Path.Combine(saveDir, "hnmo-state.json"), "{\"marker\":\"real-live\"}").ConfigureAwait(false);

            var snapshotsRoot = Path.Combine(saveDir, "restore-snapshots");
            var incompleteId = "20261217T130000000Z-nomfpg";
            var incompleteDir = Path.Combine(snapshotsRoot, incompleteId);
            Directory.CreateDirectory(Path.Combine(incompleteDir, "save"));
            Directory.CreateDirectory(Path.Combine(incompleteDir, "db"));
            await File.WriteAllTextAsync(Path.Combine(incompleteDir, "save", "hnmo-state.json"), "{\"marker\":\"stale\"}").ConfigureAwait(false);
            await using (var gz = new GZipStream(File.Create(Path.Combine(incompleteDir, "db", "hnmo.sql.gz")), CompressionLevel.Fastest))
            await using (var sw = new StreamWriter(gz, Encoding.UTF8))
            {
                await sw.WriteAsync("DROP TABLE IF EXISTS snap_guard;\n").ConfigureAwait(false);
            }

            var rbIncomplete = await launcher.RollbackPendingSnapshotAsync(saveDir, incompleteId, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(rbIncomplete.Ok, Is.False);
            Assert.That(rbIncomplete.StatusCode, Is.EqualTo(409));
            Assert.That(await File.ReadAllTextAsync(Path.Combine(saveDir, "hnmo-state.json")).ConfigureAwait(false), Is.EqualTo("{\"marker\":\"real-live\"}"));
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT val FROM snap_guard;").ConfigureAwait(false), Is.EqualTo("live-row"));
            Assert.That(ControlOperations.DiscardRestoreSnapshot(saveDir, incompleteId), Is.True);

            var stop = await launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(stop.Ok, Is.True, stop.Error);
        }
        finally
        {
            StopPostgresBestEffort(bin, dbDir);
            DeleteTempFolder(folder);
        }
    }

    /// <summary>
    /// i369: a missing or cut-off rescue copy is refused before anything is dropped, a whole one brings the data back, and a
    /// backup which can't be opened never counts as restored.
    /// </summary>
    [Test]
    public async Task RealPostgres_DamagedRescueCopyChangesNothingAndUnreadableBackupIsNoSuccessAsync()
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-rescue-copy");
        var port = FreeEphemeralPort();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(Path.Combine(folder, "server"));

        try
        {
            var launcher = NewRealPostgresLauncher(folder, bin, port);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo", "CREATE TABLE rescue(val text); INSERT INTO rescue(val) VALUES ('half-restored');").ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(saveDir, "hnmo-state.json"), "{\"marker\":\"now\"}").ConfigureAwait(false);

            const string runId = "20261222T110000000Z-rescue";
            var runDir = Path.Combine(saveDir, "restore-snapshots", runId);
            var dump = Path.Combine(runDir, "db", "hnmo.sql.gz");
            Directory.CreateDirectory(Path.Combine(runDir, "save"));
            Directory.CreateDirectory(Path.Combine(runDir, "db"));
            await File.WriteAllTextAsync(Path.Combine(runDir, "save", "hnmo-state.json"), "{\"marker\":\"before\"}").ConfigureAwait(false);
            await File.WriteAllTextAsync(
                Path.Combine(runDir, "snapshot-manifest.json"),
                JsonSerializer.Serialize(new RestoreSnapshotManifest
                {
                    RunId = runId,
                    State = "in-progress",
                    CreatedUtc = DateTimeOffset.UtcNow,
                    HasSaveFiles = true,
                    Databases = ["hnmo"],
                    PreExistingDatabases = ["hnmo"],
                    TargetDatabases = ["hnmo"],
                })).ConfigureAwait(false);

            async Task AssertRefusedAsync(string reason)
            {
                var refused = await launcher.RollbackPendingSnapshotAsync(saveDir, runId, allowDatabaseRestore: true).ConfigureAwait(false);
                Assert.That(refused.Ok, Is.False, reason);
                Assert.That(refused.StatusCode, Is.EqualTo(409), reason);
                Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT val FROM rescue;").ConfigureAwait(false), Is.EqualTo("half-restored"), reason);
                Assert.That(await File.ReadAllTextAsync(Path.Combine(saveDir, "hnmo-state.json")).ConfigureAwait(false), Is.EqualTo("{\"marker\":\"now\"}"), reason);
                Assert.That(File.Exists(Path.Combine(runDir, "snapshot-manifest.json")), Is.True, reason);
            }

            await AssertRefusedAsync("missing").ConfigureAwait(false);

            await using (var gz = new GZipStream(File.Create(dump), CompressionLevel.Fastest))
            await using (var sw = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                await sw.WriteAsync("CREATE TABLE rescue(val text);\nINSERT INTO rescue(val) VALUES ('before-restore');\n").ConfigureAwait(false);
                for (var i = 0; i < 20000; i++)
                {
                    await sw.WriteAsync($"-- {Guid.NewGuid():N}\n").ConfigureAwait(false);
                }
            }

            var whole = await File.ReadAllBytesAsync(dump).ConfigureAwait(false);
            foreach (var length in new[] { 0, whole.Length / 2, whole.Length - 8, whole.Length - 1 })
            {
                await File.WriteAllBytesAsync(dump, whole[..length]).ConfigureAwait(false);
                await AssertRefusedAsync($"cut off at {length} of {whole.Length}").ConfigureAwait(false);
            }

            await File.WriteAllBytesAsync(dump, whole).ConfigureAwait(false);
            var restored = await launcher.RollbackPendingSnapshotAsync(saveDir, runId, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(restored.Ok, Is.True, restored.Error);
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT val FROM rescue;").ConfigureAwait(false), Is.EqualTo("before-restore"));
            Assert.That(await File.ReadAllTextAsync(Path.Combine(saveDir, "hnmo-state.json")).ConfigureAwait(false), Is.EqualTo("{\"marker\":\"before\"}"));

            var psql = Path.Combine(bin, OperatingSystem.IsWindows() ? "psql.exe" : "psql");
            Assert.ThrowsAsync<InvalidDataException>(() => DatabaseRestoreCoordinator.RestoreSingleDatabaseFromCompressedFileAsync(
                psql, port, TestPassword, "hnmo", Path.Combine(folder, "gone.sql.gz"), CancellationToken.None));

            var stop = await launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(stop.Ok, Is.True, stop.Error);
        }
        finally
        {
            StopPostgresBestEffort(bin, dbDir);
            DeleteTempFolder(folder);
        }
    }

    /// <summary>
    /// The computer lost power in a restore: the realms stay off and postmaster.pid is left over. The rescue still puts the data back,
    /// also when another program has the database's old process number now, and that program isn't touched.
    /// </summary>
    /// <param name="isNumberTaken">Whether another program has the old process number.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RealPostgres_RescueAfterAPowerCutAsync(bool isNumberTaken)
    {
        var bin = PostgresBin();
        var folder = NewTempFolder("hnmo-pg-power-cut");
        var port = FreeEphemeralPort();
        var saveDir = Path.Combine(folder, "save");
        var dbDir = Path.Combine(saveDir, "database");
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(Path.Combine(folder, "server"));
        using var other = isNumberTaken
            ? Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("ping", "-n 600 127.0.0.1") { CreateNoWindow = true } : new ProcessStartInfo("sleep", "600"))!
            : null;

        try
        {
            var launcher = NewRealPostgresLauncher(folder, bin, port);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None).ConfigureAwait(false);
            await ExecSqlAsync(bin, port, "hnmo", "CREATE TABLE rescue(val text); INSERT INTO rescue(val) VALUES ('half-restored');").ConfigureAwait(false);

            const string runId = "20261223T060000000Z-powercut";
            var runDir = Path.Combine(saveDir, "restore-snapshots", runId);
            Directory.CreateDirectory(Path.Combine(runDir, "save"));
            Directory.CreateDirectory(Path.Combine(runDir, "db"));
            await File.WriteAllTextAsync(Path.Combine(runDir, "save", "hnmo-state.json"), "{\"marker\":\"before\"}").ConfigureAwait(false);
            await using (var gz = new GZipStream(File.Create(Path.Combine(runDir, "db", "hnmo.sql.gz")), CompressionLevel.Fastest))
            await using (var sw = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                await sw.WriteAsync("CREATE TABLE rescue(val text);\nINSERT INTO rescue(val) VALUES ('before-restore');\n").ConfigureAwait(false);
            }

            await File.WriteAllTextAsync(
                Path.Combine(runDir, "snapshot-manifest.json"),
                JsonSerializer.Serialize(new RestoreSnapshotManifest
                {
                    RunId = runId,
                    State = "in-progress",
                    CreatedUtc = DateTimeOffset.UtcNow,
                    HasSaveFiles = true,
                    Databases = ["hnmo"],
                    PreExistingDatabases = ["hnmo"],
                    TargetDatabases = ["hnmo"],
                })).ConfigureAwait(false);

            var pidFile = Path.Combine(dbDir, "postmaster.pid");
            var pidLines = await File.ReadAllLinesAsync(pidFile).ConfigureAwait(false);
            using (var postmaster = Process.GetProcessById(int.Parse(pidLines[0], CultureInfo.InvariantCulture)))
            {
                postmaster.Kill(entireProcessTree: true);
                await postmaster.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            }

            Assert.That(File.Exists(pidFile), Is.True, "left over");
            if (other is not null)
            {
                pidLines[0] = other.Id.ToString(CultureInfo.InvariantCulture);
                await File.WriteAllTextAsync(pidFile, string.Join('\n', pidLines) + "\n").ConfigureAwait(false);
            }

            launcher = NewRealPostgresLauncher(folder, bin, port);
            var restored = await launcher.RollbackPendingSnapshotAsync(saveDir, runId, allowDatabaseRestore: true).ConfigureAwait(false);
            Assert.That(restored.Ok, Is.True, restored.Error);
            Assert.That(await QueryScalarAsync(bin, port, "hnmo", "SELECT val FROM rescue;").ConfigureAwait(false), Is.EqualTo("before-restore"));
            Assert.That(await File.ReadAllTextAsync(Path.Combine(saveDir, "hnmo-state.json")).ConfigureAwait(false), Is.EqualTo("{\"marker\":\"before\"}"));
            Assert.That(other?.HasExited, Is.Not.True, "the other program goes on");

            // A database which really runs is still stopped.
            Assert.That(File.Exists(pidFile), Is.True);
            var stop = await launcher.RequestShutdownStopAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(stop.Ok, Is.True, stop.Error);
            Assert.That(File.Exists(pidFile), Is.False);
            Assert.That(await GameLauncher.IsPortOpenAsync(port, CancellationToken.None).ConfigureAwait(false), Is.False);
        }
        finally
        {
            if (other is { HasExited: false })
            {
                other.Kill();
            }

            StopPostgresBestEffort(bin, dbDir);
            DeleteTempFolder(folder);
        }
    }

    private static async Task<bool> WaitForActiveStagingWriteAsync(string saveDir, Task pendingTask, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (Directory.GetDirectories(saveDir, "database.init-*").Any(dir => Directory.EnumerateFileSystemEntries(dir).Any()))
            {
                return true;
            }

            if (pendingTask.IsCompleted)
            {
                return false;
            }

            await Task.Delay(5).ConfigureAwait(false);
        }

        return false;
    }

    internal static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin)
            || !File.Exists(Path.Combine(bin, ToolName("pg_ctl")))
            || !File.Exists(Path.Combine(bin, ToolName("initdb")))
            || !File.Exists(Path.Combine(bin, ToolName("psql")))
            || !File.Exists(Path.Combine(bin, ToolName("pg_isready"))))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL bin folder (initdb, pg_ctl, psql, pg_isready) to run real PostgreSQL lifecycle tests.");
        }

        return bin!;
    }

    private static string ToolName(string baseName) => OperatingSystem.IsWindows() ? baseName + ".exe" : baseName;

    internal static string NewTempFolder(string prefix)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static int FreeEphemeralPort()
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            if (port is not (5432 or 8080 or 8095 or 56530))
            {
                return port;
            }
        }

        throw new InvalidOperationException("Could not allocate an ephemeral test port.");
    }

    internal static (int ConnectPort, int AdminPort, int DbPort, int WebPort) ReservePortGroup() => TestPorts.FindForAllSeasonsAndWeb();

    private static GameLauncher NewRealPostgresLauncher(string folder, string bin, int port)
    {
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

    private static int ReadPostmasterPid(string dbDir)
    {
        var pidPath = Path.Combine(dbDir, "postmaster.pid");
        Assert.That(File.Exists(pidPath), Is.True, $"Expected postmaster.pid at {pidPath}");
        var firstLine = File.ReadLines(pidPath).First().Trim();
        return int.Parse(firstLine);
    }

    private static async Task<int> RunPgIsReadyAsync(string bin, int port)
    {
        using var proc = Process.Start(new ProcessStartInfo(
            Path.Combine(bin, ToolName("pg_isready")),
            ["-h", "127.0.0.1", "-p", port.ToString(), "-U", "postgres"])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        await proc.WaitForExitAsync().ConfigureAwait(false);
        return proc.ExitCode;
    }

    private static async Task<int> RunPgCtlStatusAsync(string bin, string dbDir)
    {
        using var proc = Process.Start(new ProcessStartInfo(
            Path.Combine(bin, ToolName("pg_ctl")),
            ["status", "-D", dbDir])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        await proc.WaitForExitAsync().ConfigureAwait(false);
        return proc.ExitCode;
    }

    internal static Task ExecSqlAsync(string bin, int port, string database, string sql) =>
        QueryScalarAsync(bin, port, database, sql);

    private static async Task<string> QueryScalarAsync(string bin, int port, string database, string sql)
    {
        var start = new ProcessStartInfo(
            Path.Combine(bin, ToolName("psql")),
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

    private static bool WaitForProcessExit(int pid, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (ProcessHasExited(pid))
            {
                return true;
            }

            Thread.Sleep(50);
        }

        return ProcessHasExited(pid);
    }

    private static bool ProcessHasExited(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    internal static void StopPostgresBestEffort(string bin, string dbDir, params int?[] pids)
    {
        try
        {
            if (File.Exists(Path.Combine(dbDir, "postmaster.pid")))
            {
                using var proc = Process.Start(new ProcessStartInfo(
                    Path.Combine(bin, ToolName("pg_ctl")),
                    ["stop", "-D", dbDir, "-m", "immediate", "-w", "-t", "15"])
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                });
                proc?.WaitForExit(20_000);
            }
        }
        catch
        {
        }

        foreach (var pid in pids)
        {
            if (pid is not { } p || ProcessHasExited(p))
            {
                continue;
            }

            try
            {
                using var proc = Process.GetProcessById(p);
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
            }
        }
    }

    internal static void KillPidFilesBestEffort(string saveDir)
    {
        foreach (var pidFile in new[] { "server.pid", "server-s9.pid", "server-arena.pid" })
        {
            var path = Path.Combine(saveDir, pidFile);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var pid = int.Parse(File.ReadAllText(path).Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]);
                using var proc = Process.GetProcessById(pid);
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(2000);
                }
            }
            catch
            {
            }
        }
    }

    internal static void DeleteTempFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static int ReadPidFile(string saveDir, string fileName)
    {
        var path = Path.Combine(saveDir, fileName);
        Assert.That(File.Exists(path), Is.True, $"Expected PID file {fileName} to exist");
        return int.Parse(File.ReadAllText(path).Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]);
    }

    private static bool GetBool(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static async Task<JsonDocument> PollOperationTerminalAsync(HttpClient client, string opId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            using var resp = await client.GetAsync($"/api/control/operations/{Uri.EscapeDataString(opId)}").ConfigureAwait(false);
            Assert.That((int)resp.StatusCode, Is.EqualTo(200));
            var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            var state = GetString(doc.RootElement, "state");
            if (state is "done" or "failed")
            {
                return doc;
            }

            doc.Dispose();
            await Task.Delay(50).ConfigureAwait(false);
        }

        throw new TimeoutException($"Operation {opId} remained pending past deadline");
    }

    private static async Task<ControlHostHandle> StartControlHostAsync(GameLauncher launcher, StubMultiRealmEnv env)
    {
        var hostSecret = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));
        env.Options.HostSetupToken = hostSecret;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        var app = builder.Build();
        var http = new HttpClient();
        ControlEndpoints.Map(app, launcher, null, env.Options, env.WebDir, env.WebDir, http, NullLogger.Instance);
        await app.StartAsync().ConfigureAwait(false);
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);
        return new ControlHostHandle(app, client, http);
    }

    private static RealmReadiness CreateReadiness() =>
        new(new NoopRelayFactory(), new RealmEndpointCatalog(() => [], new HttpClient(), () => null), NullLogger.Instance, new ProxyHeader.OffsetSetting(0, null));

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(25).ConfigureAwait(false);
        }

        return condition();
    }

    private static StubMultiRealmEnv CreateStubMultiRealmEnv(bool s9DataAvailable, string? behaviorLine = null, bool createDatabaseVersion = true)
    {
        var work = NewTempFolder("hnmo-conc");
        var webDir = Path.Combine(work, "web");
        var saveDir = Path.Combine(work, "save");
        var dbDir = Path.Combine(saveDir, "database");
        var serverDir = Path.Combine(work, "server");
        var pgBin = Path.Combine(work, "postgres", "bin");
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(saveDir);
        if (createDatabaseVersion)
        {
            Directory.CreateDirectory(dbDir);
        }
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(pgBin);

        var (connectPort, adminPort, dbPort, webPort) = ReservePortGroup();
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectPort,
            AdminPort = adminPort,
            DatabasePort = dbPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
        });

        var eventsPath = Path.Combine(work, "server-events.log");
        var pgLogPath = Path.Combine(work, "pg.log");
        var pgRunningFlag = Path.Combine(dbDir, "db-running.flag");
        var behaviorPath = Path.Combine(serverDir, "stub-behavior.txt");
        if (!string.IsNullOrWhiteSpace(behaviorLine))
        {
            File.WriteAllText(behaviorPath, behaviorLine);
        }

        if (createDatabaseVersion)
        {
            File.WriteAllText(Path.Combine(dbDir, "PG_VERSION"), "16\n");
        }

        File.WriteAllText(
            Path.Combine(serverDir, "stub-config.txt"),
            $"{eventsPath}\n{adminPort}\n{connectPort}\n{pgRunningFlag}\n{behaviorPath}\n");

        CompileStubExe(
            pgBin,
            "initdb.exe",
            $$"""
            using System;
            using System.IO;
            using System.Threading;
            class Program {
                static int Main(string[] args) {
                    string dbDir = "";
                    for (int i = 0; i < args.Length - 1; i++) {
                        if (args[i] == "-D") dbDir = args[i + 1];
                    }
                    if (!string.IsNullOrEmpty(dbDir)) {
                        Directory.CreateDirectory(dbDir);
                        File.WriteAllText(Path.Combine(dbDir, "initdb-started.flag"), "INITING");
                    }
                    string behaviorPath = @"{{behaviorPath}}";
                    string behavior = File.Exists(behaviorPath) ? File.ReadAllText(behaviorPath) : "";
                    if (behavior.IndexOf("initdb:delay:", StringComparison.OrdinalIgnoreCase) >= 0) {
                        foreach (string line in behavior.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
                            int ms;
                            if (line.StartsWith("initdb:delay:", StringComparison.OrdinalIgnoreCase)
                                && int.TryParse(line.Substring("initdb:delay:".Length), out ms)) {
                                Thread.Sleep(ms);
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(dbDir)) {
                        File.WriteAllText(Path.Combine(dbDir, "PG_VERSION"), "16\n");
                    }
                    return 0;
                }
            }
            """);

        var dbController = new StubDatabasePortController(dbPort);
        CompileStubExe(
            pgBin,
            "pg_ctl.exe",
            $$"""
            using System;
            using System.IO;
            using System.Net;
            using System.Net.Sockets;
            using System.Text;
            class Program {
                static void Tell(int port, string command) {
                    using (var client = new TcpClient()) {
                        client.NoDelay = true;
                        client.SendTimeout = 5000;
                        client.ReceiveTimeout = 5000;
                        client.Connect(IPAddress.Loopback, port);
                        var bytes = Encoding.ASCII.GetBytes(command + "\n");
                        var stream = client.GetStream();
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();
                        var buf = new byte[8];
                        stream.Read(buf, 0, buf.Length);
                    }
                }
                static int Main(string[] args) {
                    string cmd = args.Length > 0 ? args[0] : "";
                    string flag = @"{{pgRunningFlag}}";
                    string pmPid = @"{{Path.Combine(dbDir, "postmaster.pid")}}";
                    string log = @"{{pgLogPath}}";
                    int ctrlPort = {{dbController.ControlPort}};
                    if (cmd == "start") {
                        string parentDir = Path.GetDirectoryName(flag);
                        if (!string.IsNullOrEmpty(parentDir)) Directory.CreateDirectory(parentDir);
                        File.WriteAllText(flag, "RUNNING");
                        File.WriteAllText(pmPid, "0\n");
                        Tell(ctrlPort, "START");
                        File.AppendAllText(log, "PG_START\n");
                        return 0;
                    }
                    if (cmd == "status") {
                        if (File.Exists(flag)) return 0;
                        try { Tell(ctrlPort, "STOP"); } catch { }
                        return 1;
                    }
                    if (cmd == "stop") {
                        if (File.Exists(flag)) File.Delete(flag);
                        if (File.Exists(pmPid)) File.Delete(pmPid);
                        Tell(ctrlPort, "STOP");
                        File.AppendAllText(log, "PG_STOP\n");
                        return 0;
                    }
                    return 0;
                }
            }
            """);

        CompileStubExe(
            pgBin,
            "psql.exe",
            $$"""
            using System;
            using System.IO;
            class Program {
                static int Main(string[] args) {
                    string flag = @"{{pgRunningFlag}}";
                    if (!File.Exists(flag)) {
                        Console.Error.WriteLine("database not running");
                        return 1;
                    }
                    string cmd = "";
                    for (int i = 0; i < args.Length - 1; i++) {
                        if (args[i] == "-c") cmd = args[i + 1];
                    }
                    if (cmd.IndexOf("SHOW max_connections", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("300");
                    } else if (cmd.IndexOf("SELECT 1 FROM pg_database", StringComparison.OrdinalIgnoreCase) >= 0) {
                        Console.WriteLine("1");
                    }
                    return 0;
                }
            }
            """);

        CompileStubServer(serverDir);

        var options = new LauncherOptions
        {
            Enabled = true,
            PostgresPath = pgBin,
            ServerPath = serverDir,
            SavePath = saveDir,
            SettingsFilePath = settingsPath,
            DatabasePort = dbPort,
            DatabasePassword = TestPassword,
            HostSetupToken = "test-host-token-" + Guid.NewGuid().ToString("N")[..8],
            WebPort = webPort,
            AdminUrl = $"http://127.0.0.1:{adminPort}",
            ConnectServerPort = connectPort,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            SeasonNineDataAvailable = s9DataAvailable,
        };

        return new StubMultiRealmEnv(work, webDir, saveDir, pgRunningFlag, behaviorPath, options, connectPort, dbController);
    }

    private static void CompileStubServer(string serverDir)
    {
        CompileStubExe(
            serverDir,
            "HNMO.Startup.exe",
            """
            using System;
            using System.Diagnostics;
            using System.IO;
            using System.Net;
            using System.Net.Sockets;
            using System.Text;
            using System.Threading;
            class Program {
                static void AppendEvent(string path, string line) {
                    for (int attempt = 0; attempt < 100; attempt++) {
                        try {
                            // Only FileShare.None keeps a second writer out on Linux too; two servers stopping at once lost a line.
                            using (var gate = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                            using (var sw = new StreamWriter(fs, Encoding.UTF8)) {
                                sw.WriteLine(line);
                            }
                            return;
                        } catch (IOException) {
                            Thread.Sleep(5);
                        }
                    }
                }
                static int Main(string[] args) {
                    if (Array.IndexOf(args, "--prepare-db") >= 0) return 0;
                    string[] cfg = File.ReadAllLines("stub-config.txt");
                    string eventsPath = cfg[0].Trim();
                    int baseAdmin = int.Parse(cfg[1].Trim());
                    int baseConnect = int.Parse(cfg[2].Trim());
                    string pgFlag = cfg[3].Trim();
                    string behaviorPath = cfg[4].Trim();

                    string seasonEnv = Environment.GetEnvironmentVariable("HNMO_SEASON");
                    string season = string.IsNullOrEmpty(seasonEnv) ? "s6" : seasonEnv.Trim().ToLowerInvariant();
                    string urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? ("http://127.0.0.1:" + baseAdmin);
                    int adminPort = new Uri(urls.Split(';')[0]).Port;
                    int csPort = season == "s9" ? baseConnect + 100 : (season == "arena" ? baseConnect + 200 : (season == "classic" ? baseConnect + 300 : baseConnect));
                    string shutdownToken = Environment.GetEnvironmentVariable("HNMO_SHUTDOWN_TOKEN") ?? "";
                    int pid = Process.GetCurrentProcess().Id;

                    string behavior = File.Exists(behaviorPath) ? File.ReadAllText(behaviorPath) : "";
                    if (behavior.IndexOf(season + ":crash", StringComparison.OrdinalIgnoreCase) >= 0) {
                        AppendEvent(eventsPath, "CRASH:" + season + ":" + pid);
                        return 1;
                    }
                    if (behavior.IndexOf(season + ":delay:", StringComparison.OrdinalIgnoreCase) >= 0) {
                        string[] parts = behavior.Split(new[] { ':', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int i = 0; i < parts.Length - 2; i++) {
                            if (string.Equals(parts[i], season, StringComparison.OrdinalIgnoreCase) && parts[i + 1] == "delay") {
                                int ms;
                                if (int.TryParse(parts[i + 2], out ms)) Thread.Sleep(ms);
                            }
                        }
                    }

                    TcpListener csListener = new TcpListener(IPAddress.Loopback, csPort);
                    csListener.Start();
                    TcpListener adminListener = new TcpListener(IPAddress.Loopback, adminPort);
                    adminListener.Start();
                    Console.WriteLine("Stub realm " + season + " listening on " + csPort);
                    AppendEvent(eventsPath, "STARTED:" + season + ":" + pid);

                    bool running = true;
                    while (running) {
                        TcpClient client = null;
                        try {
                            client = adminListener.AcceptTcpClient();
                        } catch {
                            break;
                        }
                        using (client) {
                            try {
                                NetworkStream ns = client.GetStream();
                                ns.ReadTimeout = 2000;
                                byte[] buf = new byte[8192];
                                int read = ns.Read(buf, 0, buf.Length);
                                if (read <= 0) continue;
                                string reqText = Encoding.UTF8.GetString(buf, 0, read);
                                string firstLine = reqText.Split('\n')[0].Trim();
                                string pgState = File.Exists(pgFlag) ? "PG_UP" : "PG_DOWN";
                                string respBody = "{\"ok\":true}";
                                string status = "200 OK";

                                if (firstLine.StartsWith("POST /api/internal/save-players", StringComparison.OrdinalIgnoreCase)) {
                                    status = "404 Not Found";
                                    respBody = "{}";
                                } else if (firstLine.StartsWith("POST /api/host-setup/update-notice", StringComparison.OrdinalIgnoreCase)) {
                                    string latestBehavior = File.Exists(behaviorPath) ? File.ReadAllText(behaviorPath) : "";
                                    if (latestBehavior.IndexOf(season + ":save-fail", StringComparison.OrdinalIgnoreCase) >= 0) {
                                        AppendEvent(eventsPath, "SAVE_FAIL:" + season + ":" + pid + ":" + pgState);
                                        status = "500 Internal Server Error";
                                        respBody = "{\"ok\":false,\"error\":\"simulated save failure\"}";
                                    } else {
                                        AppendEvent(eventsPath, "SAVED:" + season + ":" + pid + ":" + pgState);
                                        respBody = "{\"players\":1,\"saved\":1}";
                                    }
                                } else if (firstLine.StartsWith("POST /api/internal/shutdown", StringComparison.OrdinalIgnoreCase)) {
                                    bool tokenOk = !string.IsNullOrEmpty(shutdownToken) && reqText.IndexOf(shutdownToken, StringComparison.Ordinal) >= 0;
                                    if (!tokenOk) {
                                        status = "403 Forbidden";
                                        respBody = "{\"ok\":false}";
                                    } else {
                                        AppendEvent(eventsPath, "SHUTDOWN:" + season + ":" + pid + ":" + pgState);
                                        running = false;
                                    }
                                }

                                byte[] payload = Encoding.UTF8.GetBytes(respBody);
                                byte[] headers = Encoding.UTF8.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                                ns.Write(headers, 0, headers.Length);
                                ns.Write(payload, 0, payload.Length);
                            } catch {
                            }
                        }
                    }

                    try { adminListener.Stop(); } catch { }
                    try { csListener.Stop(); } catch { }
                    return 0;
                }
            }
            """);
    }

    internal static string CompileStubExe(string folder, string exeName, string csharpSource)
    {
        var baseName = Path.GetFileNameWithoutExtension(exeName);
        var srcPath = Path.Combine(folder, baseName + ".cs");
        var outPath = Path.Combine(folder, OperatingSystem.IsWindows() ? exeName : baseName);
        File.WriteAllText(srcPath, csharpSource);
        var csc = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Microsoft.NET",
            "Framework64",
            "v4.0.30319",
            "csc.exe");
        if (OperatingSystem.IsWindows() && File.Exists(csc))
        {
            var psi = new ProcessStartInfo(csc)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/nologo");
            psi.ArgumentList.Add($"/out:{outPath}");
            psi.ArgumentList.Add(srcPath);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(30_000);
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"csc failed: {stdout}\n{stderr}");
            }

            return outPath;
        }

        var buildRoot = NewTempFolder("hnmo-stub");
        try
        {
            var csprojPath = Path.Combine(buildRoot, baseName + ".csproj");
            File.WriteAllText(Path.Combine(buildRoot, "Program.cs"), csharpSource);
            File.WriteAllText(
                csprojPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net10.0</TargetFramework>
                    <AssemblyName>{baseName}</AssemblyName>
                    <ImplicitUsings>disable</ImplicitUsings>
                    <Nullable>disable</Nullable>
                    <UseSharedCompilation>false</UseSharedCompilation>
                  </PropertyGroup>
                </Project>
                """);
            var psi = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("build");
            psi.ArgumentList.Add(csprojPath);
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("Release");
            psi.ArgumentList.Add("--nologo");
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("quiet");
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(folder);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(120_000);
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"dotnet stub build failed: {stdout}\n{stderr}");
            }

            return outPath;
        }
        finally
        {
            DeleteTempFolder(buildRoot);
        }
    }

    private sealed class ControlHostHandle(WebApplication app, HttpClient client, HttpClient innerHttp) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
            innerHttp.Dispose();
        }
    }

    private sealed class NoopRelayFactory : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal sealed class StubDatabasePortController : IDisposable
    {
        private readonly int _dbPort;
        private readonly TcpListener _ctrlListener;
        private readonly CancellationTokenSource _cts = new();
        private readonly object _gate = new();
        private readonly SemaphoreSlim _startedSignal = new(0);
        private TcpListener? _dbListener;
        private volatile bool _disposed;

        public int ControlPort { get; }

        public StubDatabasePortController(int dbPort)
        {
            this._dbPort = dbPort;
            this._ctrlListener = new TcpListener(IPAddress.Loopback, 0);
            this._ctrlListener.Start();
            this.ControlPort = ((IPEndPoint)this._ctrlListener.LocalEndpoint).Port;
            _ = Task.Run(() => this.RunControlLoopAsync());
            _ = Task.Run(() => this.RunAcceptLoopAsync());
        }

        private async Task RunControlLoopAsync()
        {
            while (!this._cts.IsCancellationRequested)
            {
                TcpClient? client = null;
                try
                {
                    client = await this._ctrlListener.AcceptTcpClientAsync(this._cts.Token).ConfigureAwait(false);
                    using (client)
                    using (var clientCts = CancellationTokenSource.CreateLinkedTokenSource(this._cts.Token))
                    {
                        clientCts.CancelAfter(5000);
                        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII, leaveOpen: true);
                        using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII, leaveOpen: true) { AutoFlush = true };
                        var cmd = await reader.ReadLineAsync(clientCts.Token).ConfigureAwait(false);
                        if (string.Equals(cmd, "START", StringComparison.OrdinalIgnoreCase))
                        {
                            this.StartDbListener();
                        }
                        else if (string.Equals(cmd, "STOP", StringComparison.OrdinalIgnoreCase))
                        {
                            this.StopDbListener();
                        }

                        await writer.WriteLineAsync("OK".AsMemory(), clientCts.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    client?.Dispose();
                }
            }
        }

        private async Task RunAcceptLoopAsync()
        {
            while (!this._cts.IsCancellationRequested)
            {
                TcpListener? listener;
                lock (this._gate)
                {
                    listener = this._dbListener;
                }

                if (listener is null)
                {
                    try
                    {
                        await this._startedSignal.WaitAsync(this._cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    continue;
                }

                try
                {
                    using var incoming = await listener.AcceptTcpClientAsync(this._cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Listener stopped during STOP or Dispose.
                }
            }
        }

        private void StartDbListener()
        {
            lock (this._gate)
            {
                if (this._disposed || this._dbListener is not null)
                {
                    return;
                }

                var listener = new TcpListener(IPAddress.Loopback, this._dbPort);
                listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Start();
                this._dbListener = listener;
            }

            if (this._startedSignal.CurrentCount == 0)
            {
                this._startedSignal.Release();
            }
        }

        private void StopDbListener()
        {
            lock (this._gate)
            {
                if (this._dbListener is { } listener)
                {
                    this._dbListener = null;
                    try
                    {
                        listener.Stop();
                        listener.Dispose();
                    }
                    catch
                    {
                    }
                }
            }
        }

        public void Dispose()
        {
            lock (this._gate)
            {
                if (this._disposed)
                {
                    return;
                }

                this._disposed = true;
            }

            this._cts.Cancel();
            this.StopDbListener();
            try
            {
                this._ctrlListener.Stop();
                this._ctrlListener.Dispose();
            }
            catch
            {
            }

            this._cts.Dispose();
            this._startedSignal.Dispose();
        }
    }

    private sealed class StubMultiRealmEnv : IDisposable
    {
        private readonly string _workDir;
        private readonly StubDatabasePortController _dbController;
        private readonly TimeSpan _savedDatabaseStartTimeout;
        private readonly TimeSpan _savedDatabaseStopTimeout;
        private readonly TimeSpan _savedDatabaseAnswerTimeout;
        private readonly TimeSpan _savedServerStartTimeout;
        private readonly TimeSpan _savedSecondaryStartTimeout;
        private readonly TimeSpan _savedGracefulShutdownTimeout;
        private readonly TimeSpan _savedProcessKillWaitTimeout;
        private readonly string? _savedSealStoreDir;
        private readonly Func<string, Pre108ProbeResult>? _savedTriStateProbe;
        private GameLauncher? _launcher;

        public StubMultiRealmEnv(
            string workDir,
            string webDir,
            string saveDir,
            string pgRunningFlagPath,
            string behaviorPath,
            LauncherOptions options,
            int connectPort,
            StubDatabasePortController dbController)
        {
            this._workDir = workDir;
            this.WebDir = webDir;
            this.SaveDir = saveDir;
            this.PgRunningFlagPath = pgRunningFlagPath;
            this.BehaviorPath = behaviorPath;
            this.Options = options;
            this.ConnectPort = connectPort;
            this._dbController = dbController;

            this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
            this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
            this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
            this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
            this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
            this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
            this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
            this._savedSealStoreDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
            this._savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;

            GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
            GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);
            GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
            GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
            GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(workDir, "seal-store");
            GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new Pre108ProbeResult([], []);
        }

        public string WebDir { get; }
        public string SaveDir { get; }
        public string PgRunningFlagPath { get; }
        public string BehaviorPath { get; }
        public LauncherOptions Options { get; }
        public int ConnectPort { get; }
        public int S9ConnectPort => this.ConnectPort + HnmoSeasonInstance.SeasonNinePortOffset;
        public int ArenaConnectPort => this.ConnectPort + HnmoSeasonInstance.ArenaPortOffset;

        public GameLauncher CreateLauncher(RealmReadiness? readiness = null)
        {
            this._launcher = new GameLauncher(this.Options, this.WebDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                WebReadiness = readiness,
                OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(true, "hub@example.test", "test-hub", ["google"], DateTimeOffset.UtcNow, "ok"),
            };
            return this._launcher;
        }

        public void Dispose()
        {
            try
            {
                try
                {
                    if (this._launcher is { } launcher)
                    {
                        launcher.StopGameAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                    }
                }
                catch
                {
                }

                this._dbController.Dispose();
                KillPidFilesBestEffort(this.SaveDir);
                DeleteTempFolder(this._workDir);
            }
            finally
            {
                GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
                GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
                GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
                GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
                GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
                GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
                GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
                GrandfatherSealStore.StoreDirectoryOverrideForTests = this._savedSealStoreDir;
                GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._savedTriStateProbe;
            }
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
