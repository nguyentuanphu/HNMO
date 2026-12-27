// <copyright file="I304AdmissionAndSyncTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Launcher.Tests;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression tests for 1.0.9 i304 #677 boot admission checks on start/restart/crash auto-restart.
/// </summary>
[TestFixture]
public class I304AdmissionAndSyncTests
{
    private TimeSpan _savedSyncWait;
    private TimeSpan _savedDatabaseStartTimeout;
    private TimeSpan _savedDatabaseStopTimeout;
    private TimeSpan _savedDatabaseAnswerTimeout;
    private TimeSpan _savedServerStartTimeout;
    private TimeSpan _savedSecondaryStartTimeout;
    private string? _savedSealDir;
    private Func<string, Pre108ProbeResult>? _savedTriStateProbe;
    private readonly List<IDisposable> _dbControllers = [];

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

    private string _saveDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._saveDir = Path.Combine(Path.GetTempPath(), "hnmo-i304-adm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._saveDir);
        this._savedSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        this._savedTriStateProbe = GrandfatherSealStore.Pre108TriStateProbeOverrideForTests;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._saveDir, "grandfather-seal");
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = static _ => new Pre108ProbeResult([], []);
    }

    [TearDown]
    public void TearDown()
    {
        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._savedSealDir;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = this._savedTriStateProbe;
        foreach (var controller in this._dbControllers)
        {
            try { controller.Dispose(); } catch { }
        }

        this._dbControllers.Clear();
        try
        {
            if (Directory.Exists(this._saveDir))
            {
                Directory.Delete(this._saveDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Test]
    public void EvaluateRealmStartOrBootAllowsPrimaryFallbackWhenNoOtherRealmRunningAndBlocksSecondary()
    {
        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
        };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var unlinkedMulti = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };

        var s6NoOther = launcher.EvaluateRealmStartOrBoot(unlinkedMulti, HnmoSeasonInstance.SeasonSix, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var s6WithS9Running = launcher.EvaluateRealmStartOrBoot(unlinkedMulti, HnmoSeasonInstance.SeasonSix, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.SeasonNine });
        var s9NoOther = launcher.EvaluateRealmStartOrBoot(unlinkedMulti, HnmoSeasonInstance.SeasonNine, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(s6NoOther.Allowed, Is.True);
            Assert.That(s6NoOther.ReasonKey, Is.EqualTo("bootPrimaryFallback"));
            Assert.That(s6NoOther.ReasonEn, Does.Contain("allowed"));
            Assert.That(s6NoOther.ReasonVi, Does.Contain("Cho phép"));
            Assert.That(s6WithS9Running.Allowed, Is.False);
            Assert.That(s9NoOther.Allowed, Is.False);
        });
    }

    /// <summary>While seasons are switched, the status says which enabled ones still wait for their turn, for the progress in the panel.</summary>
    [Test]
    public async Task StatusTellsWhichSeasonsWaitForTheirTurnAsync()
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
        });
        var options = new LauncherOptions { SavePath = this._saveDir, SettingsFilePath = settingsPath, ServerPath = this._saveDir, ServerProgram = "DummyServer" };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var gate = (SemaphoreSlim)typeof(GameLauncher).GetField("_lifecycleLock", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(launcher)!;
        Dictionary<string, bool> Waiting() => System.Text.Json.JsonSerializer.SerializeToElement(launcher.RealmStatusSnapshots()).EnumerateArray()
            .ToDictionary(r => r.GetProperty("season").GetString()!, r => r.GetProperty("waiting").GetBoolean());

        Assert.That(Waiting().Values, Has.None.True, "nothing is being switched");
        await gate.WaitAsync();
        var sync = launcher.SyncSecondaryProgramsDetailedAsync();
        var during = Waiting();
        gate.Release();
        _ = await sync;

        Assert.Multiple(() =>
        {
            Assert.That(during[HnmoSeasonInstance.SeasonSix], Is.True);
            Assert.That(during[HnmoSeasonInstance.SeasonNine], Is.True);
            Assert.That(during[HnmoSeasonInstance.Arena], Is.True);
            Assert.That(during[HnmoSeasonInstance.Classic], Is.False, "it is switched off");
            Assert.That(Waiting().Values, Has.None.True, "the switching is over");
        });
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncRefusedAdmissionPreservesOptionsAndStopsNothingAsync()
    {
        var serverDir = Path.Combine(this._saveDir, "server");
        Directory.CreateDirectory(serverDir);
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });

        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SettingsFilePath = settingsPath,
            ServerPath = serverDir,
            ServerProgram = "DummyServer",
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };
        await File.WriteAllBytesAsync(Path.Combine(serverDir, "DummyServer.dll"), []);

        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var outcome = await launcher.SyncSecondaryProgramsDetailedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Accepted, Is.False);
            Assert.That(outcome.Started, Is.EqualTo(0));
            Assert.That(outcome.Stopped, Is.EqualTo(0));
            Assert.That(options.SeasonSixEnabled, Is.False);
            Assert.That(options.SeasonNineEnabled, Is.False);
            Assert.That(options.ArenaEnabled, Is.False);
            Assert.That(options.ClassicEnabled, Is.False);
        });
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncRefusesInvalidArenaDependenciesBeforeStoppingAsync()
    {
        var serverDir = Path.Combine(this._saveDir, "server");
        Directory.CreateDirectory(serverDir);
        // Leave SettingsFilePath empty so EffectiveHostSettings returns the invalid ArenaEnabled=true
        // combination directly (HostSettingsStore.TryLoad normalizes legacy disk files off in memory).
        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SettingsFilePath = string.Empty,
            ServerPath = serverDir,
            ServerProgram = "DummyServer",
            // i324: Arena alone (no S6.3, S9 or Classic) is the only invalid Arena combination.
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };
        await File.WriteAllBytesAsync(Path.Combine(serverDir, "DummyServer.dll"), []);

        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var outcome = await launcher.SyncSecondaryProgramsDetailedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Accepted, Is.False);
            Assert.That(outcome.MessageKey, Is.EqualTo("arenaRequiresBoth"));
            Assert.That(outcome.MessageEn, Is.EqualTo("Arena needs one other season on: Season 6.3, Season 9 or Classic."));
            Assert.That(outcome.MessageVi, Is.EqualTo("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));
            Assert.That(outcome.Started, Is.EqualTo(0));
            Assert.That(outcome.Stopped, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncMissingDataS9RefusesSwitchFromS6WithoutStoppingS6Async()
    {
        var (launcher, options, settingsPath, connectBase) = this.CreateFakeHostLauncher(s6: true, s9: false, arena: false, classic: false, s9DataAvailable: true);
        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial S6 start failed: {launcher.LastError}");
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);

            // Simulate missing Data_S9 and switching s6 -> s9.
            options.SeasonNineDataAvailable = false;
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = connectBase,
                AdminPort = new Uri(options.AdminUrl).Port,
                DatabasePort = options.DatabasePort,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
            });

            var outcome = await launcher.SyncSecondaryProgramsDetailedAsync();
            var s9 = launcher.FindSecondary(HnmoSeasonInstance.SeasonNine);
            var diskAfterRefusal = HostSettingsStore.TryLoad(settingsPath);

            Assert.Multiple(() =>
            {
                Assert.That(outcome.Accepted, Is.False);
                Assert.That(outcome.StatusCode, Is.EqualTo(400));
                Assert.That(outcome.MessageKey, Is.EqualTo("s9DataMissing"));
                Assert.That(outcome.Started, Is.EqualTo(0));
                Assert.That(outcome.Stopped, Is.EqualTo(0));
                Assert.That(options.SeasonSixEnabled, Is.True);
                Assert.That(options.SeasonNineEnabled, Is.False);
                Assert.That(diskAfterRefusal?.SeasonSixEnabled, Is.True, "Refused pre-stop sync must revert SeasonSixEnabled on disk.");
                Assert.That(diskAfterRefusal?.SeasonNineEnabled, Is.False, "Refused pre-stop sync must revert SeasonNineEnabled on disk.");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True, "Running S6 must not be stopped when Data_S9 is missing.");
                Assert.That(s9?.DownReason, Is.EqualTo("missing-data"));
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncMissingDataS9WithS6S9ArenaPreservesArenaAndOptionsAsync()
    {
        var (launcher, options, settingsPath, connectBase) = this.CreateFakeHostLauncher(s6: true, s9: true, arena: true, classic: false, s9DataAvailable: true);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial S6+S9+Arena start failed: {launcher.LastError}");
            var arena = launcher.FindSecondary(HnmoSeasonInstance.Arena);
            Assert.That(arena?.Process, Is.Not.Null);
            Assert.That(arena!.Process!.HasExited, Is.False);

            options.SeasonNineDataAvailable = false;
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = connectBase,
                AdminPort = new Uri(options.AdminUrl).Port,
                DatabasePort = options.DatabasePort,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = false,
            });

            var outcome = await launcher.SyncSecondaryProgramsDetailedAsync();

            Assert.Multiple(() =>
            {
                Assert.That(outcome.Accepted, Is.False);
                Assert.That(outcome.StatusCode, Is.EqualTo(400));
                Assert.That(outcome.MessageKey, Is.EqualTo("s9DataMissing"));
                Assert.That(outcome.Started, Is.EqualTo(0));
                Assert.That(outcome.Stopped, Is.EqualTo(0));
                Assert.That(options.ArenaEnabled, Is.True, "options.ArenaEnabled must not be silently mutated to false.");
                Assert.That(arena.Process!.HasExited, Is.False, "Running Arena must not be stopped.");
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncMissingDataS9UnlinkedMarksS9MissingNotS6HubLinkRequiredAsync()
    {
        var serverDir = Path.Combine(this._saveDir, "server");
        Directory.CreateDirectory(serverDir);
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });
        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SettingsFilePath = settingsPath,
            ServerPath = serverDir,
            ServerProgram = "DummyServer",
            SeasonNineDataAvailable = false,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };
        await File.WriteAllBytesAsync(Path.Combine(serverDir, "DummyServer.dll"), []);

        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var outcome = await launcher.SyncSecondaryProgramsDetailedAsync();
        var s9 = launcher.FindSecondary(HnmoSeasonInstance.SeasonNine);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Accepted, Is.False);
            Assert.That(outcome.StatusCode, Is.EqualTo(400));
            Assert.That(outcome.MessageKey, Is.EqualTo("s9DataMissing"));
            Assert.That(s9?.DownReason, Is.EqualTo("missing-data"));
            Assert.That(launcher.DownReason, Is.Not.EqualTo(SeasonAdmissionRules.HubLinkRequiredDownReason));
            Assert.That(options.SeasonSixEnabled, Is.False);
            Assert.That(options.SeasonNineEnabled, Is.False);
        });
    }

    [Test]
    public void EvaluateRealmStartOrBootAllowsClassicWhenDataS9MissingOnUnlinkedHost()
    {
        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SeasonNineDataAvailable = false,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ClassicEnabled = true,
        };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var s9AndClassic = new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = true,
        };

        var classicDecision = launcher.EvaluateRealmStartOrBoot(s9AndClassic, HnmoSeasonInstance.Classic, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var s9Decision = launcher.EvaluateRealmStartOrBoot(s9AndClassic, HnmoSeasonInstance.SeasonNine, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(classicDecision.Allowed, Is.True);
            Assert.That(classicDecision.ReasonKey, Is.EqualTo("bootPrimaryFallback"));
            Assert.That(s9Decision.Allowed, Is.False);
        });
    }

    [Test]
    public void EvaluateRealmStartOrBootAndCloneWithoutSeasonNinePreserveGrandfatherProofForClassic()
    {
        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SeasonNineDataAvailable = false,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ClassicEnabled = true,
        };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var verifiedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            HnmoSeasonInstance.SeasonSix,
            HnmoSeasonInstance.Classic,
        };
        var settings = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = true,
            GrandfatheredMultiSeason = true,
            GrandfatheredVersion = HostSettingsStore.CurrentGrandfatherSchemaVersion,
            GrandfatheredSeasons = [HnmoSeasonInstance.Classic, HnmoSeasonInstance.SeasonSix],
            GrandfatheredSignature = "test-grandfather-hmac",
            VerifiedGrandfatheredSeasons = verifiedSet,
        };

        var cloned = GameLauncher.CloneWithoutSeasonNine(settings);
        var classicCold = launcher.EvaluateRealmStartOrBoot(
            settings,
            HnmoSeasonInstance.Classic,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var classicWhileS6Running = launcher.EvaluateRealmStartOrBoot(
            settings,
            HnmoSeasonInstance.Classic,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.SeasonSix });
        var s6WhileClassicRunning = launcher.EvaluateRealmStartOrBoot(
            settings,
            HnmoSeasonInstance.SeasonSix,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.Classic });
        var s9Decision = launcher.EvaluateRealmStartOrBoot(
            settings,
            HnmoSeasonInstance.SeasonNine,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Multiple(() =>
        {
            Assert.That(cloned.SeasonNineEnabled, Is.False);
            Assert.That(cloned.GrandfatheredMultiSeason, Is.True);
            Assert.That(cloned.GrandfatheredVersion, Is.EqualTo(HostSettingsStore.CurrentGrandfatherSchemaVersion));
            Assert.That(cloned.GrandfatheredSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.Classic, HnmoSeasonInstance.SeasonSix }));
            Assert.That(cloned.GrandfatheredSignature, Is.EqualTo("test-grandfather-hmac"));
            Assert.That(cloned.VerifiedGrandfatheredSeasons, Is.Not.Null);
            Assert.That(cloned.VerifiedGrandfatheredSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.Classic }));
            Assert.That(classicCold.Allowed, Is.True, "Grandfathered Classic must not be locked out on cold boot when S9 is enabled without Data_S9.");
            Assert.That(classicCold.IsGrandfathered, Is.True);
            Assert.That(classicWhileS6Running.Allowed, Is.True, "Grandfathered Classic must not be locked out while S6 is already running.");
            Assert.That(classicWhileS6Running.IsGrandfathered, Is.True);
            Assert.That(s6WhileClassicRunning.Allowed, Is.True);
            Assert.That(s9Decision.Allowed, Is.False, "Non-grandfathered S9 without Data_S9 must remain blocked.");
        });
    }

    [Test]
    public async Task RevertSeasonFlagsAndPersistLockedSkipsDiskWriteForAllOffInvalidArenaOrConcurrentSaveAsync()
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });

        var options = new LauncherOptions
        {
            SavePath = this._saveDir,
            SettingsFilePath = settingsPath,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };
        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);

        // 1) Initial/unconfigured all-false flags must revert in-memory options without persisting an invalid all-off config.
        launcher.RevertSeasonFlagsAndPersistLocked(
            prevS6: false,
            prevS9: false,
            prevArena: false,
            prevClassic: false,
            prevWasS6: false);
        var afterAllOff = HostSettingsStore.TryLoad(settingsPath)!;
        Assert.Multiple(() =>
        {
            Assert.That(options.SeasonSixEnabled, Is.False);
            Assert.That(options.SeasonNineEnabled, Is.False);
            Assert.That(afterAllOff.SeasonSixEnabled, Is.True, "All-off revert must never overwrite hnmo-settings.json.");
        });

        // 2) Invalid Arena dependency flags (i324: Arena alone, without S6.3, S9 or Classic) must never be written to disk.
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
        });
        launcher.RevertSeasonFlagsAndPersistLocked(
            prevS6: false,
            prevS9: false,
            prevArena: true,
            prevClassic: false,
            prevWasS6: false);
        using (var rawDoc = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath)))
        {
            Assert.Multiple(() =>
            {
                Assert.That(options.SeasonSixEnabled, Is.False);
                Assert.That(options.ArenaEnabled, Is.True);
                Assert.That(rawDoc.RootElement.GetProperty("ClassicEnabled").GetBoolean(), Is.True);
                Assert.That(rawDoc.RootElement.GetProperty("SeasonSixEnabled").GetBoolean(), Is.False);
                Assert.That(rawDoc.RootElement.GetProperty("ArenaEnabled").GetBoolean(), Is.False);
            });
        }

        // 3) Concurrent AdminPanel save (disk differs from observedSettings) must not be clobbered.
        launcher.RevertSeasonFlagsAndPersistLocked(
            prevS6: true,
            prevS9: false,
            prevArena: false,
            prevClassic: false,
            prevWasS6: true,
            observedSettings: new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
            });
        var afterConcurrent = HostSettingsStore.TryLoad(settingsPath)!;
        Assert.Multiple(() =>
        {
            Assert.That(afterConcurrent.ClassicEnabled, Is.True, "Concurrent AdminPanel settings save must not be overwritten.");
            Assert.That(afterConcurrent.SeasonSixEnabled, Is.False);
        });

        // 4) Valid revert when disk still matches observedSettings updates hnmo-settings.json cleanly.
        launcher.RevertSeasonFlagsAndPersistLocked(
            prevS6: true,
            prevS9: false,
            prevArena: false,
            prevClassic: false,
            prevWasS6: true,
            observedSettings: new HostSettings
            {
                SeasonSixEnabled = false,
                SeasonNineEnabled = false,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });
        var afterValidRevert = HostSettingsStore.TryLoad(settingsPath)!;
        Assert.Multiple(() =>
        {
            Assert.That(afterValidRevert.SeasonSixEnabled, Is.True);
            Assert.That(afterValidRevert.ClassicEnabled, Is.False);
        });
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncPoolRestartPrimaryFailureRollsBackPrimaryAndArenaAsync()
    {
        var (launcher, options, settingsPath, connectBase) = this.CreateFakeHostLauncher(
            s6: true,
            s9: true,
            arena: true,
            classic: false,
            s9DataAvailable: true);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        using var watcherCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial 3-realm start failed: {launcher.LastError}");
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);

            // Season 6.3 only restarts for a fourth realm while the database's limit isn't known.
            typeof(GameLauncher).GetField("_databaseMaxConnections", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(launcher, null);

            var serverDir = options.ServerPath;
            var failOnceDirective = Path.Combine(serverDir, "s6.fail-early-exit-once");
            await File.WriteAllTextAsync(failOnceDirective, "1", watcherCts.Token);

            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = connectBase,
                AdminPort = new Uri(options.AdminUrl).Port,
                DatabasePort = options.DatabasePort,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            var outcome = await launcher.SyncSecondaryProgramsDetailedAsync();

            var s9 = launcher.FindSecondary(HnmoSeasonInstance.SeasonNine)!;
            var arena = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;
            var diskAfter = HostSettingsStore.TryLoad(settingsPath)!;

            Assert.Multiple(() =>
            {
                Assert.That(outcome.Accepted, Is.False);
                Assert.That(outcome.Stopped, Is.EqualTo(0), "All pool-restarted realms (S6, S9, Arena) must roll back cleanly.");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True, "Pool-restarted S6 must be rolled back onto standard pools.");
                Assert.That(s9.Process, Is.Not.Null);
                Assert.That(s9.Process!.HasExited, Is.False);
                Assert.That(s9.LaunchedProgramCount, Is.EqualTo(3));
                Assert.That(arena.Process, Is.Not.Null);
                Assert.That(arena.Process!.HasExited, Is.False, "Arena must also roll back once S6 is included in rollback.");
                Assert.That(arena.LaunchedProgramCount, Is.EqualTo(3));
                Assert.That(options.ClassicEnabled, Is.False);
                Assert.That(diskAfter.ClassicEnabled, Is.False);
            });
        }
        finally
        {
            await watcherCts.CancelAsync();
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SyncAndRollbackWithS9AndClassicWhenDataS9MissingAvoidsOverCountingAndRefusesSyncAsync()
    {
        var (launcher, options, settingsPath, connectBase) = this.CreateFakeHostLauncher(s6: false, s9: false, arena: false, classic: false, s9DataAvailable: false);
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = connectBase,
                AdminPort = new Uri(options.AdminUrl).Port,
                DatabasePort = options.DatabasePort,
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = true,
            });

            var syncOutcome = await launcher.SyncSecondaryProgramsDetailedAsync();
            var s9 = launcher.FindSecondary(HnmoSeasonInstance.SeasonNine)!;
            var classic = launcher.FindSecondary(HnmoSeasonInstance.Classic)!;
            var arena = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;

            var restarted = await launcher.RollbackStoppedRealmsAfterRefusedSyncAsync(
                stoppedPrimary: false,
                stoppedSecondaries: [s9, arena, classic]);

            Assert.Multiple(() =>
            {
                Assert.That(syncOutcome.Accepted, Is.False);
                Assert.That(syncOutcome.StatusCode, Is.EqualTo(400));
                Assert.That(syncOutcome.MessageKey, Is.EqualTo("s9DataMissing"));
                Assert.That(restarted, Is.EqualTo(2), "Only Classic and Arena should restart when Data_S9 is missing.");
                Assert.That(s9.Process, Is.Null);
                Assert.That(classic.LaunchedProgramCount, Is.EqualTo(2), "Skipped S9 must not inflate rollback programCount.");
                Assert.That(arena.LaunchedProgramCount, Is.EqualTo(2));
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    private (GameLauncher Launcher, LauncherOptions Options, string SettingsPath, int ConnectBase) CreateFakeHostLauncher(
        bool s6,
        bool s9,
        bool arena,
        bool classic,
        bool s9DataAvailable)
    {
        var serverDir = Path.Combine(this._saveDir, "server");
        var fakePgDir = Path.Combine(this._saveDir, "pg", "bin");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(fakePgDir);
        var fakeBuildDir = LocateFakeRealmHostBuildDir();
        CopyFakeRuntime(fakeBuildDir, serverDir, "FakeRealmHost");
        CopyFakeRuntime(fakeBuildDir, fakePgDir, "pg_ctl");
        CopyFakeRuntime(fakeBuildDir, fakePgDir, "initdb");
        CopyFakeRuntime(fakeBuildDir, fakePgDir, "psql");

        var (connectBase, adminBase, dbPort) = TestPorts.FindForAllSeasons();
        var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
        this._dbControllers.Add(dbController);
        File.WriteAllText(Path.Combine(fakePgDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectBase,
            AdminPort = adminBase,
            DatabasePort = dbPort,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
        });

        var options = new LauncherOptions
        {
            Enabled = true,
            SavePath = this._saveDir,
            SettingsFilePath = settingsPath,
            ServerPath = serverDir,
            ServerProgram = "FakeRealmHost",
            PostgresPath = fakePgDir,
            DatabasePort = dbPort,
            DatabasePassword = "test-db-password",
            HostSetupToken = "test-host-token",
            ConnectServerPort = connectBase,
            AdminUrl = $"http://127.0.0.1:{adminBase}",
            SeasonNineDataAvailable = s9DataAvailable,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
        };

        return (new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance), options, settingsPath, connectBase);
    }

    [Test]
    public async Task RollbackStoppedRealmsAfterRefusedSyncRestartsSecondaryEvenWhenHostSettingsMarksItDisabledAsync()
    {
        var serverDir = Path.Combine(this._saveDir, "server");
        var fakePgDir = Path.Combine(this._saveDir, "pg", "bin");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(fakePgDir);
        var fakeBuildDir = LocateFakeRealmHostBuildDir();
        CopyFakeRuntime(fakeBuildDir, serverDir, "FakeRealmHost");
        CopyFakeRuntime(fakeBuildDir, fakePgDir, "pg_ctl");
        CopyFakeRuntime(fakeBuildDir, fakePgDir, "initdb");
        CopyFakeRuntime(fakeBuildDir, fakePgDir, "psql");

        var (connectBase, adminBase, dbPort) = TestPorts.FindForAllSeasons();
        var dbController = new MultiRealmRealPostgresAndConcurrencyTests.StubDatabasePortController(dbPort);
        this._dbControllers.Add(dbController);
        File.WriteAllText(Path.Combine(fakePgDir, "pg.ctrl.port"), dbController.ControlPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        // Disk settings keep Classic disabled, matching the mid-sync failure state where live settings
        // must not block rolling back the realm that was already stopped.
        HostSettingsStore.Save(settingsPath, new HostSettings
        {
            LauncherEnabled = true,
            ConnectServerPort = connectBase,
            AdminPort = adminBase,
            DatabasePort = dbPort,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        });

        var options = new LauncherOptions
        {
            Enabled = true,
            SavePath = this._saveDir,
            SettingsFilePath = settingsPath,
            ServerPath = serverDir,
            ServerProgram = "FakeRealmHost",
            PostgresPath = fakePgDir,
            DatabasePort = dbPort,
            DatabasePassword = "test-db-password",
            HostSetupToken = "test-host-token",
            ConnectServerPort = connectBase,
            AdminUrl = $"http://127.0.0.1:{adminBase}",
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
        };

        var launcher = new GameLauncher(options, this._saveDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var classic = launcher.FindSecondary(HnmoSeasonInstance.Classic);
        Assert.That(classic, Is.Not.Null);

        try
        {
            var restarted = await launcher.RollbackStoppedRealmsAfterRefusedSyncAsync(
                stoppedPrimary: false,
                stoppedSecondaries: [classic!]);

            Assert.Multiple(() =>
            {
                Assert.That(restarted, Is.EqualTo(1), $"LastError={classic!.LastError}; DownReason={classic.DownReason}");
                Assert.That(classic.Process, Is.Not.Null);
                Assert.That(classic.Process!.HasExited, Is.False);
                Assert.That(classic.LaunchedProgramCount, Is.EqualTo(1));
            });
        }
        finally
        {
            if (classic?.Process is { HasExited: false } proc)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
                catch
                {
                }
            }
        }
    }

    [Test]
    public async Task SeasonSixCrashAutoRestartRestartsCascadeStoppedArenaWhenDependenciesMetAsync()
    {
        // i324: Arena runs with any one other season. With S6.3 as Arena's only other season, an S6.3 crash
        // cascade-stops Arena, and the S6.3 crash auto-restart must bring Arena back once S6.3 runs again.
        var (launcher, _, _, _) = this.CreateFakeHostLauncher(s6: true, s9: false, arena: true, classic: false, s9DataAvailable: true);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 1,
        });

        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial S6+Arena start failed: {launcher.LastError}");

            var s6Pid0 = ReadPrimaryPid(this._saveDir);
            var arenaProg = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;
            var arenaPid0 = arenaProg.Process!.Id;

            Assert.Multiple(() =>
            {
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.False);
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.True);
            });

            await KillProcessAsync(s6Pid0);

            // Wait for S6.3 crash auto-restart AND Arena recovery.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            var s6HealedPid = s6Pid0;
            var arenaHealedPid = arenaPid0;
            while (DateTime.UtcNow < deadline)
            {
                s6HealedPid = TryReadPrimaryPid(this._saveDir) ?? s6HealedPid;
                if (arenaProg.Process is { HasExited: false } proc)
                {
                    arenaHealedPid = proc.Id;
                }

                if (s6HealedPid != s6Pid0
                    && arenaHealedPid != arenaPid0
                    && launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix)
                    && launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena))
                {
                    break;
                }

                await Task.Delay(100);
            }

            Assert.Multiple(() =>
            {
                Assert.That(s6HealedPid, Is.Not.EqualTo(s6Pid0), $"S6.3 should have auto-restarted with a new PID. LastError={launcher.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(arenaHealedPid, Is.Not.EqualTo(arenaPid0), $"Arena should have restarted after S6.3 crash recovery. ArenaLastError={arenaProg.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.True);
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SeasonSixCrashKeepsArenaRunningWhileAnotherSeasonStillRunsAsync()
    {
        // i324: Arena needs only one other running season. When S6.3 crashes while S9 still runs, Arena is
        // not cascade-stopped: it keeps the same process while S6.3 auto-restarts.
        var (launcher, _, _, _) = this.CreateFakeHostLauncher(s6: true, s9: true, arena: true, classic: false, s9DataAvailable: true);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 1,
        });

        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial S6+S9+Arena start failed: {launcher.LastError}");

            var s6Pid0 = ReadPrimaryPid(this._saveDir);
            var arenaProg = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;
            var arenaProc0 = arenaProg.Process!;
            var arenaPid0 = arenaProc0.Id;

            await KillProcessAsync(s6Pid0);

            var deadline = DateTime.UtcNow.AddSeconds(15);
            var s6HealedPid = s6Pid0;
            var arenaEverDown = false;
            while (DateTime.UtcNow < deadline)
            {
                s6HealedPid = TryReadPrimaryPid(this._saveDir) ?? s6HealedPid;
                if (arenaProc0.HasExited || !ReferenceEquals(arenaProg.Process, arenaProc0))
                {
                    arenaEverDown = true;
                }

                if (s6HealedPid != s6Pid0 && launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix))
                {
                    break;
                }

                await Task.Delay(100);
            }

            Assert.Multiple(() =>
            {
                Assert.That(s6HealedPid, Is.Not.EqualTo(s6Pid0), $"S6.3 should have auto-restarted with a new PID. LastError={launcher.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.True);
                Assert.That(arenaEverDown, Is.False, $"Arena must keep running while Season 9 still runs. ArenaLastError={arenaProg.LastError}");
                Assert.That(arenaProc0.HasExited, Is.False);
                Assert.That(arenaProg.Process?.Id, Is.EqualTo(arenaPid0));
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.True);
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SeasonSixCrashDelayExplicitArenaStopKeepsArenaStoppedAfterPrimaryRecoveryAsync()
    {
        var (launcher, _, _, _) = this.CreateFakeHostLauncher(s6: true, s9: false, arena: true, classic: false, s9DataAvailable: true);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 2,
        });

        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial S6+Arena start failed: {launcher.LastError}");

            var s6Pid0 = int.Parse((await File.ReadAllTextAsync(Path.Combine(this._saveDir, "server.pid"))).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]);
            var arenaProg = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;

            using (var s6Proc = System.Diagnostics.Process.GetProcessById(s6Pid0))
            {
                s6Proc.Kill(entireProcessTree: true);
                await s6Proc.WaitForExitAsync();
            }

            // Wait until Arena is cascade-stopped while S6.3 is still in its crash auto-restart delay.
            var cascadeDeadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < cascadeDeadline && launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena))
            {
                await Task.Delay(50);
            }

            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.False, "Arena should have cascade-stopped after S6.3 exited.");
            Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.False, "S6.3 should still be waiting in crash delay.");

            // User explicitly stops Arena during the S6.3 crash delay.
            var stopArena = await launcher.StopRealmOutcomeAsync(HnmoSeasonInstance.Arena);
            Assert.That(stopArena.State, Is.EqualTo(RealmOperationState.Done), $"Explicit Arena stop failed: {stopArena}");

            // Wait for S6.3 crash auto-restart to complete.
            var healDeadline = DateTime.UtcNow.AddSeconds(15);
            var s6HealedPid = s6Pid0;
            while (DateTime.UtcNow < healDeadline)
            {
                var pidPath = Path.Combine(this._saveDir, "server.pid");
                if (File.Exists(pidPath))
                {
                    var pidText = (await File.ReadAllTextAsync(pidPath)).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                    if (int.TryParse(pidText, out var currentS6Pid))
                    {
                        s6HealedPid = currentS6Pid;
                    }
                }

                if (s6HealedPid != s6Pid0 && launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix))
                {
                    break;
                }

                await Task.Delay(100);
            }

            // Give any unintended cascade-recovery a moment to surface if it were to happen.
            await Task.Delay(500);

            Assert.Multiple(() =>
            {
                Assert.That(s6HealedPid, Is.Not.EqualTo(s6Pid0), $"S6.3 should have auto-restarted with a new PID. LastError={launcher.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.False, "Arena must stay stopped after user explicitly stopped it during S6.3 crash delay.");
                Assert.That(arenaProg.Process, Is.Null);
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SeasonNineCrashAutoRestartCascadesAndRecoversArenaAsync()
    {
        var (launcher, _, _, _) = this.CreateFakeHostLauncher(s6: false, s9: true, arena: true, classic: false, s9DataAvailable: true);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 1,
        });

        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial S9+Arena start failed: {launcher.LastError}");

            var s9Prog = launcher.FindSecondary(HnmoSeasonInstance.SeasonNine)!;
            var arenaProg = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;
            var s9Pid0 = s9Prog.Process!.Id;
            var arenaPid0 = arenaProg.Process!.Id;

            using (var s9Proc = System.Diagnostics.Process.GetProcessById(s9Pid0))
            {
                s9Proc.Kill(entireProcessTree: true);
                await s9Proc.WaitForExitAsync();
            }

            var deadline = DateTime.UtcNow.AddSeconds(15);
            var s9HealedPid = s9Pid0;
            var arenaHealedPid = arenaPid0;
            while (DateTime.UtcNow < deadline)
            {
                if (s9Prog.Process is { HasExited: false } s9Cur)
                {
                    s9HealedPid = s9Cur.Id;
                }

                if (arenaProg.Process is { HasExited: false } arenaCur)
                {
                    arenaHealedPid = arenaCur.Id;
                }

                if (s9HealedPid != s9Pid0
                    && arenaHealedPid != arenaPid0
                    && launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine)
                    && launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena))
                {
                    break;
                }

                await Task.Delay(100);
            }

            Assert.Multiple(() =>
            {
                Assert.That(s9HealedPid, Is.Not.EqualTo(s9Pid0), $"S9 should have auto-restarted with a new PID. S9LastError={s9Prog.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.SeasonNine), Is.True);
                Assert.That(arenaHealedPid, Is.Not.EqualTo(arenaPid0), $"Arena should have cascade-stopped and restarted after S9 recovery. ArenaLastError={arenaProg.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.True);
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    private static int ReadPrimaryPid(string saveDir) =>
        TryReadPrimaryPid(saveDir) ?? throw new InvalidOperationException("server.pid is missing or unreadable.");

    private static int? TryReadPrimaryPid(string saveDir)
    {
        var pidPath = Path.Combine(saveDir, "server.pid");
        if (!File.Exists(pidPath))
        {
            return null;
        }

        try
        {
            var parts = File.ReadAllText(pidPath).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 && int.TryParse(parts[0], out var pid) ? pid : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task KillProcessAsync(int pid)
    {
        using var proc = System.Diagnostics.Process.GetProcessById(pid);
        proc.Kill(entireProcessTree: true);
        await proc.WaitForExitAsync();
    }

    [Test]
    public async Task ClassicCrashAutoRestartCascadesAndRecoversArenaAsync()
    {
        var (launcher, _, _, _) = this.CreateFakeHostLauncher(s6: false, s9: false, arena: true, classic: true, s9DataAvailable: false);
        launcher.OverrideHubLinkReaderForTest = () => new HostHubLinkStatus(true, "h@example.test", "acc-test", ["google"], DateTimeOffset.UtcNow, "ok");
        MaintenanceSettings.Save(this._saveDir, new MaintenanceSettings
        {
            AutoRestartOnCrash = true,
            MaxCrashRestartsPerHour = 10,
            CrashRestartDelaySeconds = 1,
        });

        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial Classic+Arena start failed: {launcher.LastError}");
            Assert.Multiple(() =>
            {
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.True);
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.True);
            });

            var classicProg = launcher.FindSecondary(HnmoSeasonInstance.Classic)!;
            var arenaProg = launcher.FindSecondary(HnmoSeasonInstance.Arena)!;
            var classicPid0 = classicProg.Process!.Id;
            var arenaPid0 = arenaProg.Process!.Id;

            using (var classicProc = System.Diagnostics.Process.GetProcessById(classicPid0))
            {
                classicProc.Kill(entireProcessTree: true);
                await classicProc.WaitForExitAsync();
            }

            var deadline = DateTime.UtcNow.AddSeconds(15);
            var classicHealedPid = classicPid0;
            var arenaHealedPid = arenaPid0;
            while (DateTime.UtcNow < deadline)
            {
                if (classicProg.Process is { HasExited: false } classicCur)
                {
                    classicHealedPid = classicCur.Id;
                }

                if (arenaProg.Process is { HasExited: false } arenaCur)
                {
                    arenaHealedPid = arenaCur.Id;
                }

                if (classicHealedPid != classicPid0
                    && arenaHealedPid != arenaPid0
                    && launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic)
                    && launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena))
                {
                    break;
                }

                await Task.Delay(100);
            }

            Assert.Multiple(() =>
            {
                Assert.That(classicHealedPid, Is.Not.EqualTo(classicPid0), $"Classic should have auto-restarted with a new PID. ClassicLastError={classicProg.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.True);
                Assert.That(arenaHealedPid, Is.Not.EqualTo(arenaPid0), $"Arena should have cascade-stopped and restarted after Classic recovery. ArenaLastError={arenaProg.LastError}");
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Arena), Is.True);
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    [Test]
    public async Task SyncSecondaryProgramsDetailedAsyncUnlinkedMultiSeasonRefusesBeforeStoppingClassicAsync()
    {
        var (launcher, options, settingsPath, _) = this.CreateFakeHostLauncher(s6: false, s9: false, arena: false, classic: true, s9DataAvailable: true);
        try
        {
            var initial = await launcher.StartGameOutcomeAsync();
            Assert.That(initial.State, Is.EqualTo(RealmOperationState.Done), $"Initial Classic start failed: {launcher.LastError}");

            var classicProg = launcher.FindSecondary(HnmoSeasonInstance.Classic)!;
            var classicPid0 = classicProg.Process!.Id;

            // Requesting unlinked multi-season (S6 + S9) while Classic is running must be refused before stopping Classic.
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                LauncherEnabled = true,
                ConnectServerPort = options.ConnectServerPort,
                AdminPort = HostSettingsStore.TryLoad(settingsPath)!.AdminPort,
                DatabasePort = options.DatabasePort,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = false,
                ClassicEnabled = false,
            });

            var sync = await launcher.SyncSecondaryProgramsDetailedAsync();
            var persisted = HostSettingsStore.TryLoad(settingsPath)!;

            Assert.Multiple(() =>
            {
                Assert.That(sync.Accepted, Is.False);
                Assert.That(sync.StatusCode, Is.EqualTo(409));
                Assert.That(sync.MessageKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
                Assert.That(sync.Stopped, Is.EqualTo(0));
                Assert.That(launcher.IsRealmRunningForTest(HnmoSeasonInstance.Classic), Is.True);
                Assert.That(classicProg.Process?.Id, Is.EqualTo(classicPid0));
                Assert.That(persisted.ClassicEnabled, Is.True);
                Assert.That(persisted.SeasonSixEnabled, Is.False);
                Assert.That(persisted.SeasonNineEnabled, Is.False);
                Assert.That(options.ClassicEnabled, Is.True);
                Assert.That(options.SeasonSixEnabled, Is.False);
                Assert.That(options.SeasonNineEnabled, Is.False);
            });
        }
        finally
        {
            await launcher.StopAsync(CancellationToken.None);
        }
    }

    internal static string LocateFakeRealmHostBuildDir()
    {
        var tfm = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Name;
        var config = new DirectoryInfo(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))!).Name;
        var projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        var preferred = Path.Combine(projectDir, "FakeRealmHost", "bin", config, tfm);
        if (File.Exists(Path.Combine(preferred, "FakeRealmHost.runtimeconfig.json")))
        {
            return preferred;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "FakeRealmHost");
            if (Directory.Exists(candidate))
            {
                var found = Directory.EnumerateFiles(candidate, "FakeRealmHost.runtimeconfig.json", SearchOption.AllDirectories).FirstOrDefault();
                if (found is not null)
                {
                    return Path.GetDirectoryName(found)!;
                }
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate compiled FakeRealmHost.dll.");
    }

    internal static void CopyFakeRuntime(string buildDir, string dstDir, string targetName)
    {
        var exeExt = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        foreach (var asset in new[] { "FakeRealmHost.dll", "FakeRealmHost.deps.json", "FakeRealmHost.runtimeconfig.json" })
        {
            File.Copy(Path.Combine(buildDir, asset), Path.Combine(dstDir, asset), overwrite: true);
        }

        File.Copy(Path.Combine(buildDir, "FakeRealmHost" + exeExt), Path.Combine(dstDir, targetName + exeExt), overwrite: true);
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
}
