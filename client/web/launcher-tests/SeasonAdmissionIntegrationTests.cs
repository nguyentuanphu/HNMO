// <copyright file="SeasonAdmissionIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first TDD tests for Step 1: truthful launcher control HTTP replies (400/409/202),
/// S6-hidden <c>/data/seasons.json</c> for S9-only and Classic-only hosts, and real PostgreSQL
/// S9-only / Classic-only / Hub-linked All-4 database topologies via <see cref="GameLauncher"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonAdmissionIntegrationTests
{
    private TimeSpan _savedSyncWait;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;

    /// <summary>On a busy computer a start takes longer than the 15 seconds after which the launcher answers "accepted".</summary>
    [SetUp]
    public void WaitLongerForAStart()
    {
        this._savedSyncWait = GameLauncher.ControlSyncWaitTimeout;
        this._savedDatabaseStartTimeout = GameLauncher.DatabaseStartTimeout;
        this._savedDatabaseStopTimeout = GameLauncher.DatabaseStopTimeout;
        this._savedDatabaseAnswerTimeout = GameLauncher.DatabaseAnswerTimeout;
        this._savedServerStartTimeout = GameLauncher.ServerStartTimeout;
        this._savedSecondaryStartTimeout = GameLauncher.SecondaryStartTimeout;
        GameLauncher.ControlSyncWaitTimeout = TimeSpan.FromSeconds(60);
        GameLauncher.DatabaseStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseStopTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.DatabaseAnswerTimeout = TimeSpan.FromSeconds(10);
        GameLauncher.ServerStartTimeout = TimeSpan.FromSeconds(15);
        GameLauncher.SecondaryStartTimeout = TimeSpan.FromSeconds(15);
    }

    /// <summary>Sets the usual wait again.</summary>
    [TearDown]
    public void WaitAsUsual()
    {
        GameLauncher.ControlSyncWaitTimeout = this._savedSyncWait;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
    }

    private const string PostgresBinVariable = "HNMO_TEST_POSTGRES_BIN";
    private static readonly string Secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private const string TestPassword = "launcher-test-pw";

    private TimeSpan _savedEndpointWaitWindow;

    [SetUp]
    public void SetUp()
    {
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);

        // On a slow computer a stop takes longer than the usual 250 ms, and the answer would be 202 instead of the result.
        this._savedEndpointWaitWindow = GameLauncher.EndpointWaitWindow;
        GameLauncher.EndpointWaitWindow = TimeSpan.FromSeconds(15);
    }

    [TearDown]
    public void TearDown()
    {
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        GameLauncher.EndpointWaitWindow = this._savedEndpointWaitWindow;
    }

    /// <summary>
    /// Truthful <c>/api/control</c> replies: unknown season key returns 400 (never mapped to s6),
    /// and unlinked multi-season start returns 409 Conflict instead of discarding false with ok=true.
    /// </summary>
    [Test]
    public async Task ControlEndpointsReturnTruthful400And409AndHideS6WhenDisabledAsync()
    {
        var root = CreateTempFolder("hnmo-ctrl-truth-");
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            DatabasePassword = TestPassword,
        });

        var missingPostgres = Path.Combine(root, "missing-postgres");
        Directory.CreateDirectory(missingPostgres);
        File.WriteAllBytes(Path.Combine(missingPostgres, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl"), []);

        var options = new LauncherOptions
        {
            Enabled = true,
            HostSetupToken = Secret,
            SavePath = save,
            SettingsFilePath = settingsPath,
            PostgresPath = missingPostgres,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            DatabasePassword = TestPassword,
        };

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(LocalUrl(0));
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        using var http = new HttpClient();
        ControlEndpoints.Map(app, launcher, null, options, root, root, http, NullLogger.Instance);
        app.MapGet("/data/seasons.json", () => ControlEndpoints.BuildSeasonsPayload(options, launcher, null));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            // Unknown key must return 400 BadRequest, NEVER s6!
            var unknownStart = await host.PostAsync("/api/control/realms/unknown/start", null);
            Assert.That(unknownStart.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            var unknownRestart = await host.PostAsync("/api/control/realms/not-a-season/restart", null);
            Assert.That(unknownRestart.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            // Canonical classic key is recognized cleanly (currently disabled -> 400 seasonDisabled, NOT 400 Unknown).
            var classicDisabledStart = await host.PostAsync("/api/control/realms/classic/start", null);
            Assert.That(classicDisabledStart.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var classicDisabledBody = await classicDisabledStart.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(classicDisabledBody.GetProperty("messageKey").GetString(), Is.EqualTo("seasonDisabled"));

            // S6-only start when S6 is disabled in S9-only mode must return 400 seasonDisabled, NOT ok=true!
            var disabledS6Start = await host.PostAsync("/api/control/realms/s6/start", null);
            Assert.That(disabledS6Start.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var disabledS6Body = await disabledS6Start.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(disabledS6Body.GetProperty("messageKey").GetString(), Is.EqualTo("seasonDisabled"));

            // Save unlinked S6 + S9 directly -> /api/control/start MUST fall back via EvaluateBoot without blocking primary S6!
            // With no Postgres/binary on disk here, EvaluateBoot accepts S6 fallback, marks S9 hub-link-required, and fails only on missing runtime.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                DatabasePassword = TestPassword,
            });
            var statusUnlinked = await host.GetFromJsonAsync<JsonElement>("/api/control/status");
            Assert.That(statusUnlinked.GetProperty("hubLinked").GetBoolean(), Is.False);
            Assert.That(statusUnlinked.GetProperty("maxConcurrentSeasons").GetInt32(), Is.EqualTo(1));

            var (startStatus, unlinkedBody) = await PostAndWaitControlOutcomeAsync(host, "/api/control/start");
            Assert.That(startStatus, Is.Not.EqualTo(HttpStatusCode.OK));
            Assert.That(unlinkedBody.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(unlinkedBody.GetProperty("messageKey").GetString(), Is.Not.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));

            // Syncing S9 while unlinked & S6 running refuses with 409, sets DownReason = hub-link-required, and reverts refused flags on disk.
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonSix, true);
            var unlinkedSync = await host.PostAsync("/api/control/seasons/sync", null);
            Assert.That(unlinkedSync.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var unlinkedSyncBody = await unlinkedSync.Content.ReadFromJsonAsync<JsonElement>();
            var s9Snap = unlinkedSyncBody.GetProperty("realmStatuses").EnumerateArray().Single(e => e.GetProperty("season").GetString() == "s9");
            Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
            var diskAfterUnlinkedSync = HostSettingsStore.TryLoad(settingsPath);
            Assert.That(diskAfterUnlinkedSync?.SeasonSixEnabled, Is.False);
            Assert.That(diskAfterUnlinkedSync?.SeasonNineEnabled, Is.True);

            // Simulate non-grandfathered unlink downgrade with 2 running realms: per-realm restart refuses 409 BEFORE stopping,
            // while host /api/control/restart uses EvaluateBoot fallback (fails cleanly on serverProgramMissing -> 400, not admission).
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                DatabasePassword = TestPassword,
            });
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonNine, true);
            var blockedRestartS6 = await host.PostAsync("/api/control/realms/s6/restart", null);
            Assert.That(blockedRestartS6.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var restartS6Body = await blockedRestartS6.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(restartS6Body.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));

            var (restartStatus, restartAllBody) = await PostAndWaitControlOutcomeAsync(host, "/api/control/restart");
            Assert.That(restartStatus, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(restartAllBody.GetProperty("messageKey").GetString(), Is.EqualTo("serverProgramMissing"));

            // Disabling S9 in settings and syncing succeeds (200 OK) while Hub-linked status reflects maxConcurrentSeasons=4.
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonNine, false);
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, DatabasePassword = TestPassword });
            var downgradeSync = await host.PostAsync("/api/control/seasons/sync", null);
            Assert.That(downgradeSync.StatusCode, Is.EqualTo(HttpStatusCode.OK), await downgradeSync.Content.ReadAsStringAsync());

            var pubPemTruth = WriteValidHubLinkReceipt(save);
            launcher.OverrideAdmissionServiceForTest = () => HNMO.Integrity.SeasonAdmissionService.CreateForTests(save, pubPemTruth);
            var statusLinked = await host.GetFromJsonAsync<JsonElement>("/api/control/status");
            Assert.That(statusLinked.GetProperty("hubLinked").GetBoolean(), Is.True);
            Assert.That(statusLinked.GetProperty("maxConcurrentSeasons").GetInt32(), Is.EqualTo(4));
            launcher.OverrideAdmissionServiceForTest = null;
            launcher.MarkRealmRunningForTest(HnmoSeasonInstance.SeasonSix, false);

            // Switch to S9-only -> /data/seasons.json hides s6 and exposes s9 only; switch to Classic-only -> hides s6 and exposes classic only.
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true, DatabasePassword = TestPassword });
            var s9Seasons = await host.GetFromJsonAsync<JsonElement>("/data/seasons.json");
            Assert.That(s9Seasons.GetProperty("s6").GetBoolean(), Is.False);
            Assert.That(s9Seasons.GetProperty("s9").GetBoolean(), Is.True);
            Assert.That(s9Seasons.GetProperty("connect").GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(s9Seasons.GetProperty("connect").GetProperty("s9").GetInt32(), Is.GreaterThan(0));

            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true, DatabasePassword = TestPassword });
            var classicSeasons = await host.GetFromJsonAsync<JsonElement>("/data/seasons.json");
            Assert.That(classicSeasons.GetProperty("s6").GetBoolean(), Is.False);
            Assert.That(classicSeasons.GetProperty("classic").GetBoolean(), Is.True);
            Assert.That(classicSeasons.GetProperty("connect").GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(classicSeasons.GetProperty("connect").GetProperty("classic").GetInt32(), Is.GreaterThan(0));
        }
        finally
        {
            await app.StopAsync();
            DeleteFolder(root);
        }
    }

    /// <summary>
    /// Real PostgreSQL topology test verifying <see cref="GameLauncher"/> admission + database provisioning
    /// for S9-only unlinked, Classic-only unlinked, and Hub-linked All-4 (S6+S9+Arena+Classic) topologies.
    /// </summary>
    [Test]
    public async Task RealPostgresAdmissionAndTopologyForS9OnlyClassicOnlyAndHubLinkedAllFourAsync()
    {
        var bin = PostgresBin();
        GameLauncher.ControlSyncWaitTimeout = this._savedSyncWait;
        GameLauncher.DatabaseStartTimeout = this._savedDatabaseStartTimeout;
        GameLauncher.DatabaseStopTimeout = this._savedDatabaseStopTimeout;
        GameLauncher.DatabaseAnswerTimeout = this._savedDatabaseAnswerTimeout;
        GameLauncher.ServerStartTimeout = this._savedServerStartTimeout;
        GameLauncher.SecondaryStartTimeout = this._savedSecondaryStartTimeout;
        var root = CreateTempFolder("hnmo-topo-pg-");
        var save = Path.Combine(root, "save");
        var databaseDir = Path.Combine(save, "database");
        Directory.CreateDirectory(save);
        var pgPort = FreePort();
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);

        try
        {
            await StartPostgresClusterAsync(bin, databaseDir, pgPort, root);

            // 1. S9-only unlinked host: EnsureDatabaseRunningAsync + EnsureAdmission + S9 database created, S6 hidden in control status.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
            });
            var options = new LauncherOptions
            {
                Enabled = true,
                HostSetupToken = Secret,
                SavePath = save,
                SettingsFilePath = settingsPath,
                PostgresPath = bin,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
            };
            var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            await launcher.EnsureDatabaseRunningAsync(CancellationToken.None);
            var s9Decision = await launcher.CheckAdmissionForStartAsync(null, CancellationToken.None);
            Assert.That(s9Decision.Allowed, Is.True, "Unlinked S9-only host must be admitted");
            Assert.That(s9Decision.EnabledCount, Is.EqualTo(1));

            // 2. Classic-only unlinked host: admitted as 1 playable season; classic key resolves to hnmo_classic.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ClassicEnabled = true,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
            });
            var classicDecision = await launcher.CheckAdmissionForStartAsync(HnmoSeasonInstance.Classic, CancellationToken.None);
            Assert.That(classicDecision.Allowed, Is.True, "Unlinked Classic-only host must be admitted");
            Assert.That(classicDecision.EnabledCount, Is.EqualTo(1));
            await launcher.EnsureSeasonDatabaseExistsForTestAsync(HnmoSeasonInstance.Classic, CancellationToken.None);
            Assert.That(await DatabaseExistsAsync(bin, pgPort, "hnmo_classic"), Is.True);

            // 3. Unlinked All-4 MUST be refused while Hub-linked All-4 is admitted cleanly on Real PG.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
                DatabasePort = pgPort,
                DatabasePassword = TestPassword,
            });
            var deniedAll4 = await launcher.CheckAdmissionForStartAsync(null, CancellationToken.None);
            Assert.That(deniedAll4.Allowed, Is.False);
            Assert.That(deniedAll4.ReasonKey, Is.EqualTo("hubLinkRequiredForMultiSeason"));

            var pubPem = WriteValidHubLinkReceipt(save);
            var linkedLauncher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            linkedLauncher.OverrideAdmissionServiceForTest = () => HNMO.Integrity.SeasonAdmissionService.CreateForTests(save, pubPem);
            var allowedAll4 = await linkedLauncher.CheckAdmissionForStartAsync(null, CancellationToken.None);
            Assert.That(allowedAll4.Allowed, Is.True);
            Assert.That(allowedAll4.EnabledCount, Is.EqualTo(4));

            foreach (var db in HnmoSeasonInstance.AllDatabases)
            {
                await RunPsqlCommandAsync(bin, pgPort, "postgres", $"DROP DATABASE IF EXISTS \"{db}\";");
                await RunPsqlCommandAsync(bin, pgPort, "postgres", $"CREATE DATABASE \"{db}\";");
                Assert.That(await DatabaseExistsAsync(bin, pgPort, db), Is.True);
            }
        }
        finally
        {
            StopPostgresCluster(bin, databaseDir);
            DeleteFolder(root);
        }
    }

    /// <summary>
    /// Major 1: toggling Season 6.3 off/on at runtime via <c>/api/control/seasons/sync</c> stops S6 and starts S9,
    /// then stops S9 and starts S6 again without leaking processes or open ports.
    /// </summary>
    [Test]
    public async Task RuntimeSeasonSixSwitchStopsAndStartsRealmsOnSyncAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: false,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var current = HostSettingsStore.TryLoad(settingsPath)!;
        current.SeasonSixEnabled = false;
        current.SeasonNineEnabled = true;
        HostSettingsStore.Save(settingsPath, current);

        using var toS9Resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(toS9Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.False, "Disabling S6 at runtime must close S6 ports");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.True, "Switching S6->S9 must start S9");

        current = HostSettingsStore.TryLoad(settingsPath)!;
        current.SeasonSixEnabled = true;
        current.SeasonNineEnabled = false;
        HostSettingsStore.Save(settingsPath, current);

        using var toS6Resp = await env.Http.PostAsync("/api/control/seasons/sync", null).ConfigureAwait(false);
        Assert.That(toS6Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False, "Switching S9->S6 must stop S9");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True, "Switching S9->S6 must start S6");
    }

    /// <summary>
    /// Major 2: unexpected crash auto-restart enforces admission before respawning secondary realms and sets <c>hub-link-required</c>.
    /// </summary>
    [Test]
    public async Task CrashAutoRestartRefusesUnadmittedSecondaryAndSetsHubLinkRequiredDownReasonAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: true).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));

        // Revoke Hub link at runtime and simulate S9 crashing -> wait for crash watch handler to record incident so it cannot
        // later overwrite DownReason, then run auto-restart admission path -> refuses respawn and marks hub-link-required.
        env.Launcher.OverrideHubLinkReaderForTest = static () => new HostHubLinkStatus(false, null, null, [], null, "unlinked");
        var s9Pid = await env.ReadCurrentPidAsync("s9").ConfigureAwait(false);
        using (var proc = Process.GetProcessById(s9Pid))
        {
            proc.Kill(entireProcessTree: true);
            await proc.WaitForExitAsync().ConfigureAwait(false);
        }

        var incidentDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < incidentDeadline && CrashWatchStore.ListIncidents(env.SaveDir).Count == 0)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }

        await env.Launcher.TryAutoRestartSecondaryForTestAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);

        var status = await env.Http.GetFromJsonAsync<JsonElement>("/api/control/status").ConfigureAwait(false);
        var s9Snap = status.GetProperty("realmStatuses").EnumerateArray().Single(e => e.GetProperty("season").GetString() == "s9");
        Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
    }

    /// <summary>
    /// Major 3: unlinked multi-season <c>/api/control/start</c> and <c>/api/control/restart</c> use primary fallback
    /// without mutating disk config or locking out the host AdminPanel.
    /// </summary>
    [Test]
    public async Task UnlinkedMultiSeasonStartAndRestartFallBackToPrimaryAndNeverLockOutAdminPanelAsync()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: false,
            hubLinked: false).ConfigureAwait(false);

        var (startStatus, startBody) = await PostAndWaitControlOutcomeAsync(env.Http, "/api/control/start").ConfigureAwait(false);
        Assert.That(startStatus, Is.EqualTo(HttpStatusCode.OK), startBody.ToString());
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True, "Primary S6 and AdminPanel must come up");
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False, "Secondary S9 stays off until linked");

        var status = await env.Http.GetFromJsonAsync<JsonElement>("/api/control/status").ConfigureAwait(false);
        var s9Snap = status.GetProperty("realmStatuses").EnumerateArray().Single(e => e.GetProperty("season").GetString() == "s9");
        Assert.That(s9Snap.GetProperty("downReason").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));

        var onDiskAfterStart = HostSettingsStore.TryLoad(Path.Combine(env.SaveDir, HostSettingsStore.FileName))!;
        Assert.That(onDiskAfterStart.SeasonSixEnabled, Is.True);
        Assert.That(onDiskAfterStart.SeasonNineEnabled, Is.True, "Disk multi-season configuration must stay intact");

        var (restartStatus, restartBody) = await PostAndWaitControlOutcomeAsync(env.Http, "/api/control/restart").ConfigureAwait(false);
        Assert.That(restartStatus, Is.EqualTo(HttpStatusCode.OK), restartBody.ToString());
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.True);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Major 6: Arena requires at least one other season RUNNING (keeps running when S9 stops while S6 stays up,
    /// cleanly cascade-stops Arena instead of orphaning it if HTTP s6/stop is allowed while S9 is enabled-but-stopped,
    /// refuses HTTP stop of the last paired season with 400 when S9 is also disabled in config,
    /// returns 409 when no other season is running, and cascades cleanly when the last paired season stops/crashes).
    /// </summary>
    [Test]
    public async Task ArenaRequiresOneOtherSeasonRunningCascadesOnStopAndFailedStopReturnsNon200Async()
    {
        await using var env = await RealmLifecycleControlTests.TestHostEnv.CreateAsync(
            s6Enabled: true,
            s9Enabled: true,
            arenaEnabled: true,
            hubLinked: true).ConfigureAwait(false);
        Assert.That((await env.Launcher.StartGameOutcomeAsync().ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True);

        // Stop S9 while S6 + Arena remain -> Arena must NOT cascade-stop because S6 is still running.
        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false), Is.True);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s9"), CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True, "Arena must stay running while S6 remains up");

        // With S6+S9+Arena still enabled in config and S9 stopped at runtime, CheckStopRealm allows HTTP s6/stop;
        // it returns 200 OK and MUST cleanly cascade-stop Arena rather than leaving it orphaned.
        using var allowedStopS6WithS9Configured = await env.Http.PostAsJsonAsync("/api/control/realms/s6/stop", new { }).ConfigureAwait(false);
        Assert.That(allowedStopS6WithS9Configured.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.False, "Arena must cascade stop cleanly and never be orphaned when HTTP s6/stop proceeds");

        // Restart S6 and Arena, then disable S9 in host settings so only S6 + Arena are configured; HTTP stop of S6 must refuse with 400 (NEVER 200!).
        Assert.That((await env.Launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That((await env.Launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True);

        var settingsPath = Path.Combine(env.SaveDir, HostSettingsStore.FileName);
        var settings = HostSettingsStore.TryLoad(settingsPath)!;
        settings.SeasonNineEnabled = false;
        HostSettingsStore.Save(settingsPath, settings);

        using var refusedStopS6 = await env.Http.PostAsJsonAsync("/api/control/realms/s6/stop", new { }).ConfigureAwait(false);
        Assert.That(refusedStopS6.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Stop S6 internally (last remaining paired season) -> Arena must cascade-stop cleanly; subsequent arena/start returns 409.
        Assert.That(await env.Launcher.StopRealmAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false), Is.True);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("s6"), CancellationToken.None).ConfigureAwait(false), Is.False);
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.False, "Arena must cascade stop when the last paired season (S6) stops");

        using var deniedArenaStart = await env.Http.PostAsJsonAsync("/api/control/realms/arena/start", new { }).ConfigureAwait(false);
        Assert.That(deniedArenaStart.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var deniedBody = await deniedArenaStart.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(deniedBody, Does.Contain("arenaRequiresRunningRealms"));

        // Start S6 and Arena again -> unexpected crash of the last remaining paired season (S6) also cascades stop to Arena.
        Assert.That((await env.Launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.SeasonSix).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That((await env.Launcher.StartRealmOutcomeAsync(HnmoSeasonInstance.Arena).ConfigureAwait(false)).State, Is.EqualTo(RealmOperationState.Done));
        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.True);

        var s6Pid = await env.ReadCurrentPidAsync("s6").ConfigureAwait(false);
        using (var s6Proc = Process.GetProcessById(s6Pid))
        {
            s6Proc.Kill(entireProcessTree: true);
            await s6Proc.WaitForExitAsync().ConfigureAwait(false);
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false))
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        Assert.That(await GameLauncher.IsPortOpenAsync(env.ConnectPortFor("arena"), CancellationToken.None).ConfigureAwait(false), Is.False, "Arena must cascade stop when the last paired season (S6) crashes");
    }

    /// <summary>
    /// Minor 8: Escrow and Stripe test-topup webhooks route through active primary AdminPanel when S6.3 is disabled.
    /// </summary>
    [Test]
    public async Task WebsiteEscrowAndStripeWebhooksRouteToActivePrimaryWhenSeasonSixDisabledAsync()
    {
        var handler = new RecordingUpstreamHandler();
        var portalOptions = new PortalOptions
        {
            ApiBaseUrl = "http://127.0.0.1:18096",
            ConnectServerPort = 44506,
        };

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(LocalUrl(0));
        builder.Services.AddHttpClient();
        builder.Services.AddSingleton<IHttpClientFactory>(new StubHttpClientFactory(handler));
        builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("per-visitor", l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); }));

        await using var app = builder.Build();
        app.UseRateLimiter();
        Website.Map(
            app,
            portalOptions,
            app.Services.GetRequiredService<IHttpClientFactory>(),
            resolveSeasonNineApiBaseUrl: () => "http://127.0.0.1:18096",
            resolveArenaApiBaseUrl: () => null,
            resolveSeasonSixApiBaseUrl: () => null,
            resolveClassicApiBaseUrl: () => null);
        await app.StartAsync().ConfigureAwait(false);

        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var escrowResp = await client.PostAsync(
                "/website/escrow/direct/webhook/contract-123",
                new StringContent("{\"event\":\"settled\"}", Encoding.UTF8, "application/json")).ConfigureAwait(false);
            Assert.That(escrowResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var stripeReq = new HttpRequestMessage(HttpMethod.Post, "/test-topup/stripe/webhook")
            {
                Content = new StringContent("{\"id\":\"evt_1\"}", Encoding.UTF8, "application/json"),
            };
            stripeReq.Headers.TryAddWithoutValidation("Stripe-Signature", "t=1,v1=abc");
            using var stripeResp = await client.SendAsync(stripeReq).ConfigureAwait(false);
            Assert.That(stripeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(handler.Urls, Does.Contain("http://127.0.0.1:18096/api/website/escrow/direct/webhook/contract-123"));
            Assert.That(handler.Urls, Does.Contain("http://127.0.0.1:18096/api/website/test-topup/stripe/webhook"));
            Assert.That(handler.Urls.Any(u => u.Contains("18095", StringComparison.Ordinal)), Is.False);
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Minor 9: <c>saveRestorePending</c> responses return genuine Vietnamese <c>messageVi</c> text instead of English fallback.
    /// </summary>
    [Test]
    public async Task SaveRestorePendingReturnsVietnameseMessageViAsync()
    {
        var root = CreateTempFolder("hnmo-restore-vi-");
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = true, DatabasePassword = TestPassword });
        await File.WriteAllTextAsync(Path.Combine(root, "version.json"), """{"version":"1.0.8"}""").ConfigureAwait(false);

        var updateDir = Path.Combine(save, "updates", "1.0.9");
        Directory.CreateDirectory(updateDir);
        var plan = new UpdatePlan(root, "1.0.8", "1.0.9", Path.Combine(updateDir, "files"), Path.Combine(updateDir, "backup"), [], [], Path.Combine(updateDir, "save.zip"), 8080, 8095);
        await File.WriteAllTextAsync(Path.Combine(updateDir, "plan.json"), JsonSerializer.Serialize(plan)).ConfigureAwait(false);
        UpdateApplier.WriteVerifyMarker(updateDir, UpdateApplier.VerifyMarker.For(plan, started: true) with { FilesBack = true, SaveBack = false });

        try
        {
            var launcher = new GameLauncher(
                new LauncherOptions { Enabled = true, SavePath = save, ServerPath = Path.Combine(root, "server"), SettingsFilePath = settingsPath, DatabasePassword = TestPassword },
                root,
                new StubLifetime(),
                NullLogger<GameLauncher>.Instance);

            var outcome = await launcher.StartGameOutcomeAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(outcome.State, Is.EqualTo(RealmOperationState.Failed));
                Assert.That(outcome.MessageKey, Is.EqualTo("saveRestorePending"));
                Assert.That(outcome.MessageEn, Does.Contain("Restore the backup"));
                Assert.That(outcome.MessageVi, Does.Contain("Hãy khôi phục bản sao lưu").And.Not.EqualTo(outcome.MessageEn));
            });
        }
        finally
        {
            DeleteFolder(root);
        }
    }

    private static async Task<(HttpStatusCode StatusCode, JsonElement Body)> PostAndWaitControlOutcomeAsync(HttpClient client, string path)
    {
        using var resp = await client.PostAsync(path, null).ConfigureAwait(false);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        if (resp.StatusCode != HttpStatusCode.Accepted)
        {
            return (resp.StatusCode, body);
        }

        var opId = body.GetProperty("operationId").GetString()!;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            using var pollResp = await client.GetAsync($"/api/control/operations/{Uri.EscapeDataString(opId)}").ConfigureAwait(false);
            var pollBody = await pollResp.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
            var state = pollBody.GetProperty("status").GetString();
            if (state is "done" or "failed")
            {
                var status = pollBody.GetProperty("ok").GetBoolean()
                    ? HttpStatusCode.OK
                    : (pollBody.TryGetProperty("messageKey", out var keyEl) && keyEl.GetString() is "serverProgramMissing" or "seasonDisabled" or "unknownRealm" or "arenaRequiresBoth" or "arenaRequiresBothRealms" or "atLeastOneSeasonRequired"
                        ? HttpStatusCode.BadRequest
                        : HttpStatusCode.Conflict);
                return (status, pollBody);
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        throw new TimeoutException($"Operation '{opId}' for '{path}' did not complete within 30s.");
    }

    private sealed class RecordingUpstreamHandler : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Urls.Add(request.RequestUri?.ToString() ?? string.Empty);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static byte[] WriteValidHubLinkReceipt(string saveDir)
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(pair.Public);
        writer.Flush();
        var pubPem = Encoding.ASCII.GetBytes(writer.ToString());

        var machine = HostMachineIdentity.MachineId;
        var legacy = HostMachineIdentity.LegacyMachineId;
        var folder = FolderIdentity.CodeForSaveDirectory(saveDir);
        var claims = new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "hub-acc-pg",
            ["maskedEmail"] = "pg***@example.test",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = machine,
            ["legacyMachine"] = legacy,
            ["folder"] = folder,
            ["rev"] = 1,
            ["issuedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        };
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var signedBytes = Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n").Concat(payloadBytes).ToArray();
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)pair.Private);
        signer.BlockUpdate(signedBytes, 0, signedBytes.Length);
        var sig = signer.GenerateSignature();

        var state = new HostAccountLinkState
        {
            Payload = Convert.ToBase64String(payloadBytes),
            Signature = Convert.ToBase64String(sig),
            KeyId = Ed25519Verifier.ComputeKeyId(pubPem),
            AccountId = "hub-acc-pg",
            MaskedEmail = "pg***@example.test",
            AuthMethods = ["google"],
            Machine = machine,
            LegacyMachine = legacy,
            Folder = folder,
            Revision = 1,
            IssuedAtUtc = DateTimeOffset.UtcNow,
            LinkedAtUtc = DateTimeOffset.UtcNow,
        };
        File.WriteAllText(Path.Combine(saveDir, HubFolderLimits.StateFileName), new JsonObject { ["HostAccountLink"] = JsonSerializer.SerializeToNode(state) }.ToJsonString());
        return pubPem;
    }

    private static string LocalUrl(int port) => new UriBuilder("http", "127.0.0.1", port).Uri.ToString().TrimEnd('/');

    private static string PostgresBin()
    {
        var bin = Environment.GetEnvironmentVariable(PostgresBinVariable);
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            Assert.Ignore($"Set {PostgresBinVariable} to a PostgreSQL bin folder to run real-PG topology tests.");
        }

        return bin!;
    }

    private static async Task StartPostgresClusterAsync(string bin, string databaseDir, int port, string root)
    {
        var passwordFile = Path.Combine(root, "pg-pw.txt");
        await File.WriteAllTextAsync(passwordFile, TestPassword);
        RunProcess(Path.Combine(bin, ToolName("initdb")), ["-D", databaseDir, "-U", "postgres", "--pwfile", passwordFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C"], null);
        var opts = $"-p {port} -c listen_addresses=127.0.0.1";
        if (!OperatingSystem.IsWindows())
        {
            opts += $" -c unix_socket_directories={databaseDir}";
        }

        var logPath = Path.Combine(root, "pg.log");
        RunProcessNoPipes(Path.Combine(bin, ToolName("pg_ctl")), ["start", "-D", databaseDir, "-l", logPath, "-o", opts, "-w", "-t", "60"], logPath);
    }

    private static void StopPostgresCluster(string bin, string databaseDir)
    {
        if (!Directory.Exists(databaseDir))
        {
            return;
        }

        try
        {
            RunProcessNoPipes(Path.Combine(bin, ToolName("pg_ctl")), ["stop", "-D", databaseDir, "-m", "immediate", "-w", "-t", "15"], null);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static async Task<bool> DatabaseExistsAsync(string bin, int port, string db)
    {
        var result = await RunPsqlCommandAsync(bin, port, "postgres", $"SELECT 1 FROM pg_database WHERE datname = '{db}';");
        return result == "1";
    }

    private static Task<string> RunPsqlCommandAsync(string bin, int port, string db, string sql) =>
        Task.FromResult(RunProcess(Path.Combine(bin, ToolName("psql")), ["-h", "127.0.0.1", "-p", port.ToString(), "-U", "postgres", "-d", db, "-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql], TestPassword).Trim());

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
            try { p.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{Path.GetFileName(fileName)} timed out.");
        }

        if (p.ExitCode != 0)
        {
            var logText = logPath is not null && File.Exists(logPath) ? File.ReadAllText(logPath) : string.Empty;
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} exited {p.ExitCode}: {logText}");
        }
    }

    private static string RunProcess(string fileName, string[] args, string? pgPassword)
    {
        var psi = new ProcessStartInfo(fileName) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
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

        return stdout;
    }

    private static string ToolName(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string CreateTempFolder(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Verifies that StartGameOutcomeAsync and RestartGameOutcomeAsync apply GrandfatherProbeFailedDownReason
    /// even when no seal is written (!IsChecked), and preserve s6's DownReason when s6 is in UnknownProbeSeasons.
    /// </summary>
    [Test]
    public async Task StartAndRestartGameCore_WithUnknownProbeSeasons_AppliesProbeFailedDownReasonWithoutSealAsync()
    {
        var root = CreateTempFolder("hnmo-probe-unknown-start-");
        var save = Path.Combine(root, "save");
        var sealDir = Path.Combine(root, "seals");
        Directory.CreateDirectory(save);
        var prevSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevMachine = GrandfatherSealStore.MachineEntropyOverrideForTests;
        var prevTriState = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
        GrandfatherSealStore.MachineEntropyOverrideForTests = "TEST-MACHINE-START-UNKNOWN";

        try
        {
            var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                DatabasePassword = TestPassword,
            });

            // s6 failed probe (NotKnown), s9 is known -> no seal written, s9 is permitted, s6 gets GrandfatherProbeFailedDownReason.
            GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = _ => new Pre108ProbeResult(
                [HnmoSeasonInstance.SeasonNine],
                [HnmoSeasonInstance.SeasonSix]);
            var eval = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(save);
            Assert.That(eval.SealWritten, Is.False);
            Assert.That(GrandfatherSealStore.IsChecked(save), Is.False);

            var options = new LauncherOptions
            {
                Enabled = true,
                HostSetupToken = Secret,
                SavePath = save,
                SettingsFilePath = settingsPath,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                DatabasePassword = TestPassword,
            };
            var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);

            // StartGameCoreAsync (fails at missing server binary / launch after ApplyUnpermittedBootDownReasons):
            _ = await launcher.StartGameOutcomeAsync().ConfigureAwait(false);
            Assert.That(launcher.DownReason, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedDownReason));

            // It is on and should run: it is named at the end of a start, and in the host window.
            Assert.That((await launcher.FindClosedSeasonsAsync(CancellationToken.None).ConfigureAwait(false)).Select(c => c.Name), Does.Contain("Season 6.3"));

            // RestartGameCoreAsync (returns serverProgramMissing right after ApplyUnpermittedBootDownReasons):
            var restartOutcome = await launcher.RestartGameOutcomeAsync().ConfigureAwait(false);
            Assert.That(restartOutcome.State, Is.EqualTo(RealmOperationState.Failed));
            Assert.That(launcher.DownReason, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedDownReason));
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevSealDir;
            GrandfatherSealStore.MachineEntropyOverrideForTests = prevMachine;
            GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = prevTriState;
            GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
            DeleteFolder(root);
        }
    }

    private static void DeleteFolder(string dir)
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
