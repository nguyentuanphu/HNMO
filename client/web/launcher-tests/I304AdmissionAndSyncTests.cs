// <copyright file="I304AdmissionAndSyncTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Sockets;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression tests for 1.0.9 i304 #677 boot admission checks on start/restart/crash auto-restart.
/// </summary>
[TestFixture]
public class I304AdmissionAndSyncTests
{
    private string _saveDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._saveDir = Path.Combine(Path.GetTempPath(), "hnmo-i304-adm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._saveDir);
    }

    [TearDown]
    public void TearDown()
    {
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
            SeasonSixEnabled = true,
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

            Assert.Multiple(() =>
            {
                Assert.That(outcome.Accepted, Is.False);
                Assert.That(outcome.StatusCode, Is.EqualTo(400));
                Assert.That(outcome.MessageKey, Is.EqualTo("s9DataMissing"));
                Assert.That(outcome.Started, Is.EqualTo(0));
                Assert.That(outcome.Stopped, Is.EqualTo(0));
                Assert.That(options.SeasonSixEnabled, Is.True);
                Assert.That(options.SeasonNineEnabled, Is.False);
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

        var connectBase = FindFreePortPairBase(300, 3);
        var adminBase = FindFreePortPairBase(3, 1);
        var dbPort = FindFreePortPairBase(0, 5);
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

        var connectBase = FindFreePortPairBase(300, 3);
        var adminBase = FindFreePortPairBase(3, 1);
        var dbPort = FindFreePortPairBase(0, 5);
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

    private static int FindFreePortPairBase(int offset, int minBaseOffset)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var candidate = 31000 + (Random.Shared.Next(0, 1000) * 10) + minBaseOffset;
            if (IsPortFree(candidate) && IsPortFree(candidate + offset))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Could not find a free ephemeral port pair for FakeRealmHost.");
    }

    private static bool IsPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static string LocateFakeRealmHostBuildDir()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "FakeRealmHost");
            if (Directory.Exists(candidate))
            {
                var found = Directory.EnumerateFiles(candidate, "FakeRealmHost.dll", SearchOption.AllDirectories).FirstOrDefault();
                if (found is not null)
                {
                    return Path.GetDirectoryName(found)!;
                }
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate compiled FakeRealmHost.dll.");
    }

    private static void CopyFakeRuntime(string buildDir, string dstDir, string targetName)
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
