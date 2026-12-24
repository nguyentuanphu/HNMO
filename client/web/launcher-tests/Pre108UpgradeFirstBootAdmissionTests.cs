// <copyright file="Pre108UpgradeFirstBootAdmissionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL tests for 1.0.8 first-boot upgrade admission:
/// verifies <see cref="GameLauncher"/> probes pre-1.0.8 realm databases after PostgreSQL starts
/// and re-evaluates <see cref="SeasonAdmissionBootPlan"/> before launching realms, so genuine
/// populated 1.0.7 multi-season installs boot all grandfathered realms on the very first boot
/// while empty 1.0.7 databases fall back to Season 6.3 only.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class Pre108UpgradeFirstBootAdmissionTests
{
    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    private const string Pre108MigrationId = "20261212024336_AddCharacterTimedEffects";
    private const string TestPassword = "upgrade-boot-test-pw";

    private TimeSpan _savedGracefulShutdownTimeout;
    private TimeSpan _savedProcessKillWaitTimeout;
    private TimeSpan _savedEndpointWaitWindow;
    private TimeSpan _savedSyncWaitTimeout;

    [SetUp]
    public void SetUp()
    {
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        this._savedGracefulShutdownTimeout = GameLauncher.GracefulShutdownTimeout;
        this._savedProcessKillWaitTimeout = GameLauncher.ProcessKillWaitTimeout;
        this._savedEndpointWaitWindow = GameLauncher.EndpointWaitWindow;
        GameLauncher.GracefulShutdownTimeout = TimeSpan.FromSeconds(5);
        GameLauncher.ProcessKillWaitTimeout = TimeSpan.FromSeconds(2);
        GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(30);

        // A slow computer needs longer than 15 seconds for some starts; the answer would then be "accepted", not "done".
        this._savedSyncWaitTimeout = GameLauncher.ControlSyncWaitTimeout;
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(60);
    }

    [TearDown]
    public void TearDown()
    {
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        GameLauncher.GracefulShutdownTimeout = this._savedGracefulShutdownTimeout;
        GameLauncher.ProcessKillWaitTimeout = this._savedProcessKillWaitTimeout;
        GameLauncher.EndpointWaitWindow = this._savedEndpointWaitWindow;
        GameLauncher.ControlSyncWaitTimeout = this._savedSyncWaitTimeout;
    }

    /// <summary>A start is "done" once the first season is up; on a slow computer the others open their port a little later.</summary>
    private static async Task<bool> IsPortOpenSoonAsync(int port)
    {
        for (var until = DateTime.UtcNow.AddSeconds(60); DateTime.UtcNow < until; await Task.Delay(250).ConfigureAwait(false))
        {
            if (await GameLauncher.IsPortOpenAsync(port, CancellationToken.None).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    [Test]
    public async Task RealPostgres_FirstBoot_Pre108S6S9ArenaPopulated_ProbesAfterDbStartAndAdmitsAllThreeAsync()
    {
        var bin = PostgresBin();
        await using var env = await UpgradeTestEnv.CreateAsync(
            bin,
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: false).ConfigureAwait(false);

        await env.SeedPre108DatabasesAsync(
            ("hnmo", true),
            ("hnmo_s9", true),
            ("hnmo_arena", true)).ConfigureAwait(false);
        env.StopPostgresImmediate();

        Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.False, "No seal exists before first 1.0.8 boot.");

        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Done), outcome.MessageEn);

        Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
        Assert.That(
            GrandfatherSealStore.EvaluateOrRecordFirstStart(env.SaveDir),
            Is.EqualTo(new[] { "s6", "s9", "arena" }));

        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("s6")).ConfigureAwait(false), Is.True);
        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("s9")).ConfigureAwait(false), Is.True);
        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("arena")).ConfigureAwait(false), Is.True);

        var secondaryDownReasons = env.Launcher.SecondaryStatusSnapshots()
            .Select(s => s.GetType().GetProperty("downReason")?.GetValue(s)?.ToString())
            .ToList();
        Assert.That(secondaryDownReasons, Does.Not.Contain(SeasonAdmissionRules.HubLinkRequiredDownReason));

        Assert.That(await env.ReadProgramCountsAsync("s6").ConfigureAwait(false), Does.Contain("3"));
        Assert.That(await env.ReadProgramCountsAsync("s9").ConfigureAwait(false), Does.Contain("3"));
        Assert.That(await env.ReadProgramCountsAsync("arena").ConfigureAwait(false), Does.Contain("3"));

        Assert.That(
            env.Logger.Messages.Any(m => m.Contains("falling back to primary season", StringComparison.OrdinalIgnoreCase)),
            Is.False,
            "Grandfathered first boot must not log a fallback warning.");

        var onDisk = HostSettingsStore.TryLoad(env.SettingsPath)!;
        Assert.Multiple(() =>
        {
            Assert.That(onDisk.SeasonSixEnabled, Is.True);
            Assert.That(onDisk.SeasonNineEnabled, Is.True);
            Assert.That(onDisk.ArenaEnabled, Is.True);
        });

        var stopOutcome = await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(stopOutcome.State, Is.EqualTo(RealmOperationState.Done), stopOutcome.MessageEn);
    }

    [Test]
    public async Task RealPostgres_FirstBoot_Pre108EmptyDatabases_GrantsSeasonSixOnlyAsync()
    {
        var bin = PostgresBin();
        await using var env = await UpgradeTestEnv.CreateAsync(
            bin,
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            classicEnabled: false).ConfigureAwait(false);

        await env.SeedPre108DatabasesAsync(
            ("hnmo", false),
            ("hnmo_s9", false),
            ("hnmo_arena", false)).ConfigureAwait(false);
        env.StopPostgresImmediate();

        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Done), outcome.MessageEn);

        Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(env.SaveDir), Is.Empty);

        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("s6")).ConfigureAwait(false), Is.True);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.False);

        var snapshots = env.Launcher.SecondaryStatusSnapshots()
            .ToDictionary(
                s => s.GetType().GetProperty("season")!.GetValue(s)!.ToString()!,
                s => s.GetType().GetProperty("downReason")?.GetValue(s)?.ToString(),
                StringComparer.OrdinalIgnoreCase);
        Assert.That(snapshots["s9"], Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
        Assert.That(snapshots["arena"], Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));

        Assert.That(await env.ReadProgramCountsAsync("s6").ConfigureAwait(false), Does.Contain("1"));
        Assert.That(
            env.Logger.Messages.Any(m => m.Contains("falling back to primary season", StringComparison.OrdinalIgnoreCase)),
            Is.True,
            "Non-grandfathered multi-season first boot should log fallback warning after DB probe.");

        Assert.That((await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
    }

    [Test]
    public async Task RealPostgres_FirstBoot_Pre108S6ClassicArenaPopulated_AdmitsAllThreeAsync()
    {
        var bin = PostgresBin();
        await using var env = await UpgradeTestEnv.CreateAsync(
            bin,
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: true,
            classicEnabled: true).ConfigureAwait(false);

        await env.SeedPre108DatabasesAsync(
            ("hnmo", true),
            ("hnmo_classic", true),
            ("hnmo_arena", true)).ConfigureAwait(false);
        env.StopPostgresImmediate();

        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Done), outcome.MessageEn);

        Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
        Assert.That(
            GrandfatherSealStore.EvaluateOrRecordFirstStart(env.SaveDir),
            Is.EqualTo(new[] { "s6", "arena", "classic" }));

        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("s6")).ConfigureAwait(false), Is.True);
        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("classic")).ConfigureAwait(false), Is.True);
        Assert.That(await IsPortOpenSoonAsync(env.ConnectPortFor("arena")).ConfigureAwait(false), Is.True);

        Assert.That(await env.ReadProgramCountsAsync("s6").ConfigureAwait(false), Does.Contain("3"));
        Assert.That(await env.ReadProgramCountsAsync("classic").ConfigureAwait(false), Does.Contain("3"));
        Assert.That(await env.ReadProgramCountsAsync("arena").ConfigureAwait(false), Does.Contain("3"));

        Assert.That(
            env.Logger.Messages.Any(m => m.Contains("falling back to primary season", StringComparison.OrdinalIgnoreCase)),
            Is.False);

        var stopOutcome = await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false);
        Assert.That(stopOutcome.State, Is.EqualTo(RealmOperationState.Done), stopOutcome.MessageEn);
    }

    [Test]
    public async Task RealPostgres_FirstBoot_Pre108S6PopulatedClassicEmptyNoS9_GrantsSeasonSixOnlyAsync()
    {
        var bin = PostgresBin();
        await using var env = await UpgradeTestEnv.CreateAsync(
            bin,
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            classicEnabled: true).ConfigureAwait(false);

        await env.SeedPre108DatabasesAsync(
            ("hnmo", true),
            ("hnmo_classic", false)).ConfigureAwait(false);

        var (_, bootPlan) = env.Launcher.ProbePre108GrandfatherAndReevaluateBoot();

        Assert.That(GrandfatherSealStore.IsChecked(env.SaveDir), Is.True);
        Assert.That(GrandfatherSealStore.EvaluateOrRecordFirstStart(env.SaveDir), Is.Empty);
        Assert.That(bootPlan.Decision.Allowed, Is.False);
        Assert.That(bootPlan.Decision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
        Assert.That(bootPlan.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));
    }

    /// <summary>
    /// A season without characters is on too: the old seasons run at the first and at the second start, the empty one
    /// stays off with its reason, and each season's own program agrees with the launcher.
    /// </summary>
    /// <param name="old">The seasons with characters before 1.0.8.</param>
    /// <param name="on">The seasons which are switched on.</param>
    /// <param name="runs">The seasons which run.</param>
    [TestCase("s6,s9", "s6,s9,arena", "s6,s9")]
    [TestCase("s6,s9,arena", "s6,s9,arena,classic", "s6,s9,arena")]
    [TestCase("classic", "s9,classic", "classic")]
    [TestCase("s9", "s6,s9", "s9")]
    [TestCase("", "s6,s9", "s6")]
    public async Task RealPostgres_EmptySeasonStaysOffAndOldOnesRunAtTwoStartsAsync(string old, string on, string runs)
    {
        string[] seasons = ["s6", "s9", "arena", "classic"];
        await using var env = await UpgradeTestEnv.CreateAsync(
            PostgresBin(), on.Contains("s6"), on.Contains("s9"), on.Contains("arena"), on.Contains("classic")).ConfigureAwait(false);
        await env.SeedPre108DatabasesAsync(
            [.. on.Split(',').Append("s6").Distinct().Select(s => (s == "s6" ? "hnmo" : $"hnmo_{s}", old.Split(',').Contains(s)))]).ConfigureAwait(false);
        env.StopPostgresImmediate();

        for (var start = 1; start <= 2; start++)
        {
            var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);
            Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Done), $"start {start}: {outcome.MessageEn}");
            var settings = HostSettingsStore.TryLoad(env.SettingsPath)!;
            Assert.That(seasons.Where(s => HnmoSeasonInstance.IsPlayableSeason(settings, s)), Is.EquivalentTo(runs.Split(',')), $"start {start}, server program");
            foreach (var season in seasons.Where(s => s != "s6"))
            {
                var shouldRun = runs.Split(',').Contains(season);
                var open = shouldRun
                    ? await IsPortOpenSoonAsync(env.ConnectPortFor(season)).ConfigureAwait(false)
                    : await GameLauncher.IsPortOpenAsync(env.ConnectPortFor(season), CancellationToken.None).ConfigureAwait(false);
                Assert.That(open, Is.EqualTo(shouldRun), $"start {start}, {season}");
            }

            var reasons = env.Launcher.SecondaryStatusSnapshots()
                .Count(s => s.GetType().GetProperty("downReason")?.GetValue(s)?.ToString() == SeasonAdmissionRules.HubLinkRequiredDownReason);
            Assert.That(reasons, Is.EqualTo(on.Split(',').Except(runs.Split(',')).Count(s => s != "s6")), $"start {start}, reason of the empty season");
            Assert.That(
                env.Launcher.DownReason,
                on.Contains("s6") && !runs.Contains("s6") ? Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason) : Is.Null,
                $"start {start}, reason of Season 6.3");
            Assert.That(on.Split(',').Except(runs.Split(',')).Where(env.WasStarted), Is.Empty, $"start {start}, never started");

            var primary = new[] { "s6", "s9", "classic" }.First(runs.Split(',').Contains);
            var adminUrl = $"http://127.0.0.1:{settings.AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(primary)}";
            Assert.That(env.Launcher.PrimaryAdminUrl.TrimEnd('/'), Is.EqualTo(adminUrl), $"start {start}, admin panel");
            Assert.That(env.Launcher.PrimaryConnectServerPort, Is.EqualTo(env.ConnectPortFor(primary)), $"start {start}, game port");
            Assert.That(env.Logger.Messages.Last(m => m.StartsWith("HNMO is ready.", StringComparison.Ordinal)), Does.Contain(adminUrl + "/server-control"), $"start {start}, log");
            var stopped = await env.Launcher.StopGameOutcomeAsync().ConfigureAwait(false);
            Assert.That(stopped.State, Is.EqualTo(RealmOperationState.Done), stopped.MessageEn);
        }
    }

    /// <summary>
    /// A season whose old database can't be checked isn't started at all, not only named, and the Arena neither when that
    /// was its only partner. The others run.
    /// </summary>
    /// <param name="unreadable">The season whose database can't be checked.</param>
    /// <param name="on">The seasons which are switched on.</param>
    /// <param name="runs">The seasons which run.</param>
    [TestCase("s6", "s6,s9", "s9")]
    [TestCase("s9", "s6,s9", "s6")]
    [TestCase("classic", "s6,classic", "s6")]
    [TestCase("arena", "s6,arena", "s6")]
    [TestCase("s6", "s6,arena", "")]
    public async Task RealPostgres_ASeasonTakenOutByTheDataCheckNeverStartsAsync(string unreadable, string on, string runs)
    {
        await using var env = await UpgradeTestEnv.CreateAsync(
            PostgresBin(), on.Contains("s6"), on.Contains("s9"), on.Contains("arena"), on.Contains("classic")).ConfigureAwait(false);
        await env.SeedPre108DatabasesAsync([.. on.Split(',').Select(s => (DatabaseOf(s), true))]).ConfigureAwait(false);
        env.MakeUnreadableForTheCheck(DatabaseOf(unreadable));
        env.StopPostgresImmediate();

        var outcome = await env.Launcher.StartGameOutcomeAsync().WaitAsync(TimeSpan.FromMinutes(3)).ConfigureAwait(false);

        foreach (var season in on.Split(','))
        {
            Assert.That(env.WasStarted(season), Is.EqualTo(runs.Split(',').Contains(season)), $"{season}: {outcome.MessageEn}");
        }

        Assert.That(DownReasonOf(unreadable), Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedDownReason));
        if (runs.Length == 0)
        {
            Assert.That(DownReasonOf("arena"), Is.EqualTo("arena-requires-running-realms"));
        }

        static string DatabaseOf(string season) => season == "s6" ? "hnmo" : $"hnmo_{season}";

        string? DownReasonOf(string season) => season == "s6"
            ? env.Launcher.DownReason
            : env.Launcher.SecondaryStatusSnapshots()
                .Single(s => s.GetType().GetProperty("season")?.GetValue(s)?.ToString() == season) is var status
                ? status.GetType().GetProperty("downReason")?.GetValue(status)?.ToString()
                : null;
    }

    /// <summary>A season which doesn't start is named at the end: the start isn't "ready".</summary>
    [Test]
    public async Task RealPostgres_NotReadyWhileASeasonDoesNotStartAsync()
    {
        await using var env = await UpgradeTestEnv.CreateAsync(PostgresBin(), s6Enabled: true, s9Enabled: true, arenaEnabled: false, classicEnabled: false).ConfigureAwait(false);
        await env.SeedPre108DatabasesAsync(("hnmo", true), ("hnmo_s9", true)).ConfigureAwait(false);
        env.StopPostgresImmediate();
        await File.WriteAllTextAsync(Path.Combine(env.ServerDir, "s9.fail-early-exit"), "1").ConfigureAwait(false);

        var outcome = await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false);

        Assert.That(outcome.State, Is.Not.EqualTo(RealmOperationState.Failed), outcome.MessageEn);
        Assert.That(env.Logger.Messages, Has.None.StartsWith("HNMO is ready"));
        Assert.That(env.Logger.Messages, Has.Some.StartsWith("HNMO is running, but not everything is open yet: Season 9."));
    }

    /// <summary>Another program uses a season's port: the season and the port are named, also in the host window and the admin panel.</summary>
    /// <param name="s6">Whether Season 6.3 is on; else the season which can't start is the first one, and Classic runs.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RealPostgres_ASeasonWhosePortIsTakenIsNamedAsync(bool s6)
    {
        await using var env = await UpgradeTestEnv.CreateAsync(PostgresBin(), s6Enabled: s6, s9Enabled: true, arenaEnabled: false, classicEnabled: true).ConfigureAwait(false);
        await env.SeedPre108DatabasesAsync(("hnmo", true), ("hnmo_s9", true), ("hnmo_classic", true)).ConfigureAwait(false);
        env.StopPostgresImmediate();
        var port = env.ConnectPortFor("s9");
        using var other = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
        other.Start();

        var outcome = await env.Launcher.StartGameOutcomeAsync().WaitAsync(TimeSpan.FromMinutes(3)).ConfigureAwait(false);

        Assert.That(outcome.State, Is.Not.EqualTo(RealmOperationState.Failed), outcome.MessageEn);
        Assert.That(env.Logger.Messages, Has.None.StartsWith("HNMO is ready"));
        Assert.That(env.Logger.Messages, Has.Some.StartsWith($"HNMO is running, but not everything is open yet: Season 9 (port {port}). Not started: Season 9."));
        var realm = System.Text.Json.JsonSerializer.SerializeToElement(env.Launcher.RealmStatusSnapshots()).EnumerateArray().Single(r => r.GetProperty("season").GetString() == "s9");
        Assert.That(realm.GetProperty("notOpen").GetBoolean(), Is.True);
        Assert.That(realm.GetProperty("closedPortsEn").GetString(), Does.Contain($"port {port}").And.Not.Contain("keeps trying"));
        Assert.That(realm.GetProperty("closedPortsVi").GetString(), Does.Contain($"cổng {port}"));
    }

    private static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, ToolName("pg_ctl"))))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL bin folder to run real-PG first-boot upgrade tests.");
        }

        return bin!;
    }

    private static string ToolName(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static string? ResolveExpectedSealFilePath(string saveDir)
    {
        var normalized = Path.GetFullPath(saveDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var pathBytes = Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? normalized.ToLowerInvariant() : normalized);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pathBytes))[..24];
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", "grandfather-seal", $"{hash}.bin");
        }

        var systemPath = Path.Combine("/var/lib/hnmo/grandfather-seal", $"{hash}.json");
        if (File.Exists(systemPath))
        {
            return systemPath;
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        var baseDir = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        return Path.Combine(baseDir, "hnmo", "grandfather-seal", $"{hash}.json");
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            this.Messages.Enqueue(formatter(state, exception));

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private sealed class UpgradeTestEnv : IAsyncDisposable
    {
        private readonly string _postgresBin;
        private readonly int _dbPort;
        private readonly int _baseConnectPort;

        private UpgradeTestEnv(
            string rootDir,
            string saveDir,
            string serverDir,
            string settingsPath,
            string postgresBin,
            int dbPort,
            int baseConnectPort,
            GameLauncher launcher,
            RecordingLogger<GameLauncher> logger)
        {
            this.RootDir = rootDir;
            this.SaveDir = saveDir;
            this.ServerDir = serverDir;
            this.SettingsPath = settingsPath;
            this._postgresBin = postgresBin;
            this._dbPort = dbPort;
            this._baseConnectPort = baseConnectPort;
            this.Launcher = launcher;
            this.Logger = logger;
        }

        public string RootDir { get; }

        public string SaveDir { get; }

        public string ServerDir { get; }

        public string SettingsPath { get; }

        public GameLauncher Launcher { get; }

        public RecordingLogger<GameLauncher> Logger { get; }

        public string DatabaseDir => Path.Combine(this.SaveDir, "database");

        public int ConnectPortFor(string season) => this._baseConnectPort + HnmoSeasonInstance.PortOffsetFor(season);

        public static async Task<UpgradeTestEnv> CreateAsync(
            string postgresBin,
            bool s6Enabled,
            bool s9Enabled,
            bool arenaEnabled,
            bool classicEnabled)
        {
            var rootDir = Path.Combine(Path.GetTempPath(), $"hnmo-upg108-{Guid.NewGuid():N}");
            var saveDir = Path.Combine(rootDir, "save");
            var serverDir = Path.Combine(rootDir, "server");
            Directory.CreateDirectory(saveDir);
            Directory.CreateDirectory(serverDir);

            var fakeBuildDir = LocateFakeRealmHostBuildDir();
            CopyFakeRuntime(fakeBuildDir, serverDir, "FakeRealmHost");

            var baseConnectPort = ReserveFreePortBlock([0, 100, 200, 300]);
            var baseAdminPort = ReserveFreePortBlock([0, 1, 2, 3]);
            var dbPort = ReserveFreePortBlock([0]);
            var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = baseConnectPort,
                AdminPort = baseAdminPort,
                DatabasePort = dbPort,
                DatabasePassword = TestPassword,
                SeasonSixEnabled = s6Enabled,
                SeasonNineEnabled = s9Enabled,
                ArenaEnabled = arenaEnabled,
                ClassicEnabled = classicEnabled,
            });

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = saveDir,
                ServerPath = serverDir,
                ServerProgram = "FakeRealmHost",
                PostgresPath = postgresBin,
                DatabasePort = dbPort,
                DatabasePassword = TestPassword,
                SettingsFilePath = settingsPath,
                HostSetupToken = "test-upgrade-token",
                AdminUrl = $"http://127.0.0.1:{baseAdminPort}",
                ConnectServerPort = baseConnectPort,
                SeasonSixEnabled = s6Enabled,
                SeasonNineEnabled = s9Enabled,
                ArenaEnabled = arenaEnabled,
                ClassicEnabled = classicEnabled,
            };

            var logger = new RecordingLogger<GameLauncher>();
            var launcher = new GameLauncher(options, rootDir, new StubLifetime(), logger);
            var env = new UpgradeTestEnv(rootDir, saveDir, serverDir, settingsPath, postgresBin, dbPort, baseConnectPort, launcher, logger);
            await env.StartPostgresAsync().ConfigureAwait(false);
            return env;
        }

        public async Task SeedPre108DatabasesAsync(params (string Database, bool HasCharacters)[] databases)
        {
            foreach (var (db, hasCharacters) in databases)
            {
                this.RunPsql("postgres", $"DROP DATABASE IF EXISTS \"{db}\";");
                this.RunPsql("postgres", $"CREATE DATABASE \"{db}\";");
                var insertCharacter = hasCharacters
                    ? "INSERT INTO data.\"Character\" (\"Id\", \"Name\") VALUES ('00000000-0000-0000-0000-000000000001', 'Hero');"
                    : string.Empty;
                var sql = $"""
                    CREATE TABLE public."__EFMigrationsHistory" (
                        "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
                        "ProductVersion" character varying(32) NOT NULL
                    );
                    INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                    VALUES ('{Pre108MigrationId}', '10.0.2');
                    CREATE SCHEMA IF NOT EXISTS data;
                    CREATE TABLE data."Character" (
                        "Id" uuid NOT NULL PRIMARY KEY,
                        "Name" character varying(50) NOT NULL
                    );
                    {insertCharacter}
                    """;
                this.RunPsql(db, sql);
            }

            await Task.CompletedTask;
        }

        public void MakeUnreadableForTheCheck(string database)
            => this.RunPsql(database, "ALTER TABLE public.\"__EFMigrationsHistory\" RENAME COLUMN \"MigrationId\" TO \"Unknown\";");

        public bool WasStarted(string season)
        {
            var path = Path.Combine(this.ServerDir, $"{season}.events.log");
            if (!File.Exists(path))
            {
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Contains("STARTED:", StringComparison.Ordinal);
        }

        public void StopPostgresImmediate()
        {
            if (!File.Exists(Path.Combine(this.DatabaseDir, "postmaster.pid")))
            {
                return;
            }

            try
            {
                RunProcessNoPipes(
                    Path.Combine(this._postgresBin, ToolName("pg_ctl")),
                    ["stop", "-D", this.DatabaseDir, "-m", "immediate", "-w", "-t", "15"],
                    null);
            }
            catch (InvalidOperationException)
            {
            }
        }

        public async Task<List<string>> ReadProgramCountsAsync(string season)
        {
            var path = Path.Combine(this.ServerDir, $"{season}.events.log");
            if (!File.Exists(path))
            {
                return [];
            }

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var counts = new List<string>();
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith("PROGRAM_COUNT:", StringComparison.Ordinal))
                {
                    var parts = line.Split(':');
                    if (parts.Length >= 3)
                    {
                        counts.Add(parts[2]);
                    }
                }
            }

            return counts;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await this.Launcher.StopGameOutcomeAsync().ConfigureAwait(false);
            }
            catch
            {
            }

            foreach (var season in new[] { "s6", "s9", "arena", "classic" })
            {
                var eventsFile = Path.Combine(this.ServerDir, $"{season}.events.log");
                if (!File.Exists(eventsFile))
                {
                    continue;
                }

                try
                {
                    foreach (var line in await File.ReadAllLinesAsync(eventsFile).ConfigureAwait(false))
                    {
                        if (line.StartsWith("STARTED:", StringComparison.Ordinal)
                            && int.TryParse(line.Split(':')[1], out var pid))
                        {
                            try
                            {
                                using var p = Process.GetProcessById(pid);
                                if (!p.HasExited)
                                {
                                    p.Kill(entireProcessTree: true);
                                    await p.WaitForExitAsync().ConfigureAwait(false);
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            this.StopPostgresImmediate();

            try
            {
                var sealFile = ResolveExpectedSealFilePath(this.SaveDir);
                if (sealFile is not null && File.Exists(sealFile))
                {
                    File.Delete(sealFile);
                }
            }
            catch
            {
            }

            try
            {
                if (Directory.Exists(this.RootDir))
                {
                    Directory.Delete(this.RootDir, recursive: true);
                }
            }
            catch
            {
            }
        }

        private async Task StartPostgresAsync()
        {
            var passwordFile = Path.Combine(this.RootDir, "pg-pw.txt");
            await File.WriteAllTextAsync(passwordFile, TestPassword).ConfigureAwait(false);
            RunProcess(
                Path.Combine(this._postgresBin, ToolName("initdb")),
                ["-D", this.DatabaseDir, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C"],
                null);

            var opts = $"-p {this._dbPort} -c listen_addresses=127.0.0.1";
            if (!OperatingSystem.IsWindows())
            {
                opts += $" -c unix_socket_directories={this.DatabaseDir}";
            }

            var logPath = Path.Combine(this.RootDir, "pg.log");
            RunProcessNoPipes(
                Path.Combine(this._postgresBin, ToolName("pg_ctl")),
                ["start", "-D", this.DatabaseDir, "-l", logPath, "-o", opts, "-w", "-t", "60"],
                logPath);
        }

        private void RunPsql(string db, string sql) =>
            RunProcess(
                Path.Combine(this._postgresBin, ToolName("psql")),
                ["-h", "127.0.0.1", "-p", this._dbPort.ToString(), "-U", "postgres", "-d", db, "-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql],
                TestPassword);

        private static void RunProcessNoPipes(string fileName, string[] args, string? logPath)
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
                CreateNoWindow = true,
            };
            foreach (var a in args)
            {
                psi.ArgumentList.Add(a);
            }

            using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
            if (!p.WaitForExit(60_000))
            {
                try
                {
                    p.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                throw new TimeoutException($"{Path.GetFileName(fileName)} timed out.");
            }

            if (p.ExitCode != 0)
            {
                var logText = logPath is not null && File.Exists(logPath) ? File.ReadAllText(logPath) : string.Empty;
                throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {p.ExitCode}: {logText}");
            }
        }

        private static void RunProcess(string fileName, string[] args, string? pgPassword)
        {
            var psi = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var a in args)
            {
                psi.ArgumentList.Add(a);
            }

            if (pgPassword is not null)
            {
                psi.Environment["PGPASSWORD"] = pgPassword;
            }

            using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(60_000);
            if (p.ExitCode != 0)
            {
                throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {p.ExitCode}: {stderr}{stdout}");
            }
        }

        private static string LocateFakeRealmHostBuildDir()
        {
            var projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
            var tfm = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Name;
            var config = new DirectoryInfo(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!).Name;
            var preferred = Path.Combine(projectDir, "FakeRealmHost", "bin", config, tfm);
            if (File.Exists(Path.Combine(preferred, "FakeRealmHost.dll")))
            {
                return preferred;
            }

            var fallback = Directory.EnumerateFiles(Path.Combine(projectDir, "FakeRealmHost", "bin"), "FakeRealmHost.dll", SearchOption.AllDirectories).First();
            return Path.GetDirectoryName(fallback)!;
        }

        private static void CopyFakeRuntime(string buildDir, string destDir, string targetExeBaseName)
        {
            foreach (var asset in new[] { "FakeRealmHost.dll", "FakeRealmHost.deps.json", "FakeRealmHost.runtimeconfig.json" })
            {
                var src = Path.Combine(buildDir, asset);
                if (File.Exists(src))
                {
                    File.Copy(src, Path.Combine(destDir, asset), overwrite: true);
                }
            }

            var exeExt = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
            var srcExe = Path.Combine(buildDir, "FakeRealmHost" + exeExt);
            File.Copy(srcExe, Path.Combine(destDir, targetExeBaseName + exeExt), overwrite: true);
        }

        private static int ReserveFreePortBlock(int[] offsets)
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                var candidate = 47000 + Random.Shared.Next(0, 12000);
                var bound = new List<TcpListener>();
                try
                {
                    foreach (var offset in offsets)
                    {
                        var listener = new TcpListener(IPAddress.Loopback, candidate + offset);
                        listener.Start();
                        bound.Add(listener);
                    }

                    return candidate;
                }
                catch (SocketException)
                {
                }
                finally
                {
                    foreach (var listener in bound)
                    {
                        listener.Stop();
                    }
                }
            }

            throw new InvalidOperationException("Could not reserve a free port block for upgrade first-boot test.");
        }
    }
}
