// <copyright file="LauncherPathsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Tests for per-user config ownership (<see cref="LauncherPaths"/>), settings INI updates,
/// and <see cref="ProblemReporter"/> user-path preference with legacy fallback.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
internal class LauncherPathsTests
{
    /// <summary>
    /// Verifies that default launcher paths live under <c>%LocalAppData%\HNMO</c>.
    /// </summary>
    [Test]
    public void DefaultPathsLiveUnderLocalAppDataHnmo()
    {
        Assert.That(Path.GetFileName(LauncherPaths.UserDataDirectory), Is.EqualTo("HNMO"));
        Assert.That(LauncherPaths.UserConfigPath, Is.EqualTo(Path.Combine(LauncherPaths.UserDataDirectory, "config.ini")));
        Assert.That(LauncherPaths.ServersCatalogPath, Is.EqualTo(Path.Combine(LauncherPaths.UserDataDirectory, "servers.json")));
        Assert.That(LauncherPaths.CredentialsPath, Is.EqualTo(Path.Combine(LauncherPaths.UserDataDirectory, "creds.json")));
    }

    /// <summary>
    /// Verifies that seeding creates parent directories and defaults when no legacy config exists,
    /// and never overwrites an existing target file.
    /// </summary>
    [Test]
    public void EnsureUserConfigSeeded_CreatesDefaultsAndPreservesExisting()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_paths_{Guid.NewGuid():N}");
        try
        {
            var target = Path.Combine(root, "user", "HNMO", "config.ini");
            var emptyLegacyDir = Path.Combine(root, "empty-client");
            Directory.CreateDirectory(emptyLegacyDir);

            var resolved = LauncherPaths.EnsureUserConfigSeeded(emptyLegacyDir, target);
            Assert.That(resolved, Is.EqualTo(Path.GetFullPath(target)));
            Assert.That(File.Exists(target), Is.True);

            var seededText = File.ReadAllText(target);
            Assert.That(seededText, Does.Contain("[Window]"));
            Assert.That(seededText, Does.Contain("Width=1280"));
            Assert.That(seededText, Does.Contain("Locale=en"));

            File.WriteAllText(target, "[Window]\nWidth=1920\n");
            LauncherPaths.EnsureUserConfigSeeded(emptyLegacyDir, target);
            Assert.That(File.ReadAllText(target), Does.Contain("Width=1920"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that seeding migrates a legacy <c>&lt;clientDir&gt;\config.ini</c> once when user config is missing.
    /// </summary>
    [Test]
    public void EnsureUserConfigSeeded_MigratesLegacyConfigOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_mig_{Guid.NewGuid():N}");
        try
        {
            var legacyDir = Path.Combine(root, "legacy-client");
            Directory.CreateDirectory(legacyDir);
            File.WriteAllText(Path.Combine(legacyDir, "config.ini"), "[Window]\nWidth=1600\n[UI]\nLocale=vi\n");

            var target = Path.Combine(root, "user", "HNMO", "config.ini");
            LauncherPaths.EnsureUserConfigSeeded(legacyDir, target);
            Assert.That(File.ReadAllText(target), Does.Contain("Width=1600"));
            Assert.That(File.ReadAllText(target), Does.Contain("Locale=vi"));

            File.WriteAllText(Path.Combine(legacyDir, "config.ini"), "[Window]\nWidth=800\n");
            LauncherPaths.EnsureUserConfigSeeded(legacyDir, target);
            Assert.That(File.ReadAllText(target), Does.Contain("Width=1600"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientSettingsDialog.ApplyIniUpdates"/> updates existing keys,
    /// inserts missing keys into matching sections, creates missing sections, and keeps unrelated keys.
    /// </summary>
    [Test]
    public void ApplyIniUpdates_CreatesAndUpdatesKeysWithoutDroppingUnrelatedSettings()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_ini_{Guid.NewGuid():N}");
        try
        {
            var iniPath = Path.Combine(root, "HNMO", "config.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
            File.WriteAllText(iniPath, "[Window]\nWidth=1280\nCustomKeep=42\n");

            var updates = new Dictionary<string, (string Section, string Value)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Width"] = ("Window", "1920"),
                ["Windowed"] = ("Window", "0"),
                ["Locale"] = ("UI", "vi"),
            };

            ClientSettingsDialog.ApplyIniUpdates(iniPath, updates);
            var text = File.ReadAllText(iniPath);
            Assert.That(text, Does.Contain("Width=1920"));
            Assert.That(text, Does.Contain("Windowed=0"));
            Assert.That(text, Does.Contain("CustomKeep=42"));
            Assert.That(text, Does.Contain("[UI]"));
            Assert.That(text, Does.Contain("Locale=vi"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ProblemReporter"/> prefers per-user <c>config.ini</c> and <c>ServerCatalog</c>,
    /// and falls back cleanly to legacy client-folder files when per-user files are absent.
    /// </summary>
    [Test]
    public void ProblemReporter_PrefersUserConfigAndCatalog_WithLegacyFallback()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_rep_paths_{Guid.NewGuid():N}");
        try
        {
            var clientDir = Path.Combine(root, "client");
            var userDir = Path.Combine(root, "user");
            Directory.CreateDirectory(clientDir);
            Directory.CreateDirectory(userDir);

            File.WriteAllText(Path.Combine(clientDir, "config.ini"), "[UI]\nLocale=en\n[Window]\nWindowed=1\n");
            File.WriteAllText(
                Path.Combine(clientDir, HostProfile.FileName),
                """{"schemaVersion":1,"displayName":"Legacy Server","host":"legacy.example","port":44406,"season":"s6"}""");

            var missingUserIni = Path.Combine(userDir, "missing-config.ini");
            var missingCatalog = Path.Combine(userDir, "missing-servers.json");

            // Fallback to legacy client directory files.
            Assert.That(ProblemReporter.ResolveConfigIniPath(clientDir, missingUserIni), Is.EqualTo(Path.Combine(clientDir, "config.ini")));
            using (var fallbackDoc = JsonDocument.Parse(ProblemReporter.BuildSafeConfigJson(clientDir, missingUserIni, missingCatalog)))
            {
                Assert.That(fallbackDoc.RootElement.GetProperty("language").GetString(), Is.EqualTo("en"));
                Assert.That(fallbackDoc.RootElement.GetProperty("windowMode").GetString(), Is.EqualTo("windowed"));
                Assert.That(fallbackDoc.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("Legacy Server"));
                Assert.That(fallbackDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s6"));
            }

            // Prefer per-user config.ini and ServerCatalog when present.
            var userIni = Path.Combine(userDir, "config.ini");
            var catalogPath = Path.Combine(userDir, "servers.json");
            File.WriteAllText(userIni, "[UI]\nLocale=vi\n[Window]\nWindowed=0\n");
            ServerCatalog.Save(
                new[]
                {
                    new SavedServerEntry
                    {
                        ServerId = "srv-old",
                        Name = "Old Realm",
                        Host = "old.example",
                        SelectedSeason = "s6",
                        LastPlayedSeason = "s6",
                        LastPlayedUtc = DateTimeOffset.UtcNow.AddDays(-2),
                    },
                    new SavedServerEntry
                    {
                        ServerId = "srv-new",
                        Name = "Active S9 Realm",
                        Host = "new.example",
                        SelectedSeason = "s9",
                        LastPlayedSeason = "s9",
                        LastPlayedUtc = DateTimeOffset.UtcNow,
                    },
                },
                catalogPath);

            Assert.That(ProblemReporter.ResolveConfigIniPath(clientDir, userIni), Is.EqualTo(userIni));
            using (var userDoc = JsonDocument.Parse(ProblemReporter.BuildSafeConfigJson(clientDir, userIni, catalogPath)))
            {
                Assert.That(userDoc.RootElement.GetProperty("language").GetString(), Is.EqualTo("vi"));
                Assert.That(userDoc.RootElement.GetProperty("windowMode").GetString(), Is.EqualTo("fullscreen"));
                Assert.That(userDoc.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("Active S9 Realm"));
                Assert.That(userDoc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s9"));
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="LauncherPaths.TryResolveUserDataDirectory"/> prefers <c>LOCALAPPDATA</c>,
    /// falls back cleanly when blank or relative, and returns <c>null</c> if neither source is valid.
    /// </summary>
    [Test]
    public void TryResolveUserDataDirectory_PrefersLocalAppDataEnvAndRejectsBlankOrRelative()
    {
        var envBase = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "hnmo-env-local"));
        var folderBase = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "hnmo-folder-local"));

        Assert.That(
            LauncherPaths.TryResolveUserDataDirectory($"  {envBase}  ", folderBase),
            Is.EqualTo(Path.Combine(envBase, "HNMO")));
        Assert.That(
            LauncherPaths.TryResolveUserDataDirectory("   ", folderBase),
            Is.EqualTo(Path.Combine(folderBase, "HNMO")));
        Assert.That(
            LauncherPaths.TryResolveUserDataDirectory("relative/path", folderBase),
            Is.EqualTo(Path.Combine(folderBase, "HNMO")));
        Assert.That(LauncherPaths.TryResolveUserDataDirectory(null, string.Empty), Is.Null);
        Assert.That(LauncherPaths.TryResolveUserDataDirectory("   ", "relative\\path"), Is.Null);
    }

    /// <summary>
    /// Verifies that blank legacy client directories seed default config values without leaving temp files.
    /// </summary>
    [Test]
    public void EnsureUserConfigSeeded_BlankLegacyDirSeedsDefaultsAndLeavesNoTempFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_blank_leg_{Guid.NewGuid():N}");
        try
        {
            var target = Path.Combine(root, "HNMO", "config.ini");
            var resolved = LauncherPaths.EnsureUserConfigSeeded("   ", target);

            Assert.That(resolved, Is.EqualTo(Path.GetFullPath(target)));
            Assert.That(File.Exists(target), Is.True);
            Assert.That(File.ReadAllText(target), Does.Contain("Width=1280"));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"), Is.Empty);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that concurrent <see cref="LauncherPaths.EnsureUserConfigSeeded"/> calls never overwrite
    /// or corrupt the winning file and leave no temporary files behind.
    /// </summary>
    [Test]
    public void EnsureUserConfigSeeded_ConcurrentCallsPreserveWinnerAndLeaveNoTempFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_race_{Guid.NewGuid():N}");
        try
        {
            var legacyA = Path.Combine(root, "legacyA");
            var legacyB = Path.Combine(root, "legacyB");
            Directory.CreateDirectory(legacyA);
            Directory.CreateDirectory(legacyB);

            const string payloadA = "[Window]\nWidth=1600\nHeight=900\n";
            const string payloadB = "[Window]\nWidth=1920\nHeight=1080\n";
            File.WriteAllText(Path.Combine(legacyA, "config.ini"), payloadA);
            File.WriteAllText(Path.Combine(legacyB, "config.ini"), payloadB);

            var target = Path.Combine(root, "user", "HNMO", "config.ini");
            const int workers = 8;
            using var startGate = new Barrier(workers);
            var tasks = Enumerable.Range(0, workers).Select(i => Task.Factory.StartNew(() =>
            {
                var sourceDir = (i % 3) switch
                {
                    0 => legacyA,
                    1 => legacyB,
                    _ => "   ",
                };
                startGate.SignalAndWait();
                return LauncherPaths.EnsureUserConfigSeeded(sourceDir, target);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

            var results = Task.WhenAll(tasks).GetAwaiter().GetResult();
            Assert.That(results, Has.All.EqualTo(Path.GetFullPath(target)));

            var actual = File.ReadAllText(target);
            var matchesExpected = actual == payloadA
                || actual == payloadB
                || (actual.Contains("Width=1280", StringComparison.Ordinal)
                    && actual.Contains("Locale=en", StringComparison.Ordinal)
                    && actual.Contains("PostProcessing=0", StringComparison.Ordinal));
            Assert.That(matchesExpected, Is.True, $"Unexpected seeded content: {actual}");
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"), Is.Empty);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientSettingsDialog.ApplyIniUpdates"/> respects INI sections and comments,
    /// inserts missing keys inside the matching section, and replaces atomically without leaving temp files.
    /// </summary>
    [Test]
    public void ApplyIniUpdates_RespectsSectionsCommentsAndLeavesNoTempFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_ini_sec_{Guid.NewGuid():N}");
        try
        {
            var iniDir = Path.Combine(root, "HNMO");
            var iniPath = Path.Combine(iniDir, "config.ini");
            Directory.CreateDirectory(iniDir);
            File.WriteAllLines(iniPath, new[]
            {
                "Width=500",
                string.Empty,
                "[Window]",
                "; Width=777",
                "# Windowed=1",
                "Width=1280",
                "CustomKeep=42",
                string.Empty,
                "[Audio]",
                "Width=640",
                "Locale=fr",
                "SoundVolume=3",
            });

            var updates = new Dictionary<string, (string Section, string Value)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Width"] = ("Window", "1920"),
                ["Windowed"] = ("Window", "0"),
                ["Locale"] = ("UI", "vi"),
            };

            ClientSettingsDialog.ApplyIniUpdates(iniPath, updates);
            var lines = File.ReadAllLines(iniPath).ToList();
            var windowIdx = lines.IndexOf("[Window]");
            var audioIdx = lines.IndexOf("[Audio]");
            var uiIdx = lines.IndexOf("[UI]");

            Assert.That(windowIdx, Is.GreaterThan(0));
            Assert.That(audioIdx, Is.GreaterThan(windowIdx));
            Assert.That(uiIdx, Is.GreaterThan(audioIdx));
            Assert.That(lines.Take(windowIdx), Does.Contain("Width=500"));

            var windowLines = lines.Skip(windowIdx + 1).Take(audioIdx - windowIdx - 1).ToList();
            Assert.That(windowLines, Does.Contain("; Width=777"));
            Assert.That(windowLines, Does.Contain("# Windowed=1"));
            Assert.That(windowLines, Does.Contain("Width=1920"));
            Assert.That(windowLines, Does.Contain("CustomKeep=42"));
            Assert.That(windowLines, Does.Contain("Windowed=0"));

            var audioLines = lines.Skip(audioIdx + 1).Take(uiIdx - audioIdx - 1).ToList();
            Assert.That(audioLines, Does.Contain("Width=640"));
            Assert.That(audioLines, Does.Contain("Locale=fr"));
            Assert.That(audioLines, Does.Contain("SoundVolume=3"));

            var uiLines = lines.Skip(uiIdx + 1).ToList();
            Assert.That(uiLines, Does.Contain("Locale=vi"));
            Assert.That(Directory.GetFiles(iniDir, "*.tmp"), Is.Empty);

            var overrides = ClientSettingsDialog.ReadIniOverrides(iniPath);
            Assert.That(overrides.Width, Is.EqualTo(1920));
            Assert.That(overrides.Height, Is.Null);
            Assert.That(overrides.Windowed, Is.False);
            Assert.That(overrides.SoundVolume, Is.EqualTo(3));
            Assert.That(overrides.MusicVolume, Is.Null);
            Assert.That(overrides.Locale, Is.EqualTo("vi"));
            Assert.That(overrides.EnhancedLighting, Is.Null);
            Assert.That(overrides.DynamicLights, Is.Null);
            Assert.That(overrides.PostProcessing, Is.Null);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientSettingsDialog.ReadIniOverrides"/> ignores matching keys in wrong
    /// sections, sectionless entries, and comments, while matching valid sections case-insensitively.
    /// </summary>
    [Test]
    public void ReadIniOverrides_IgnoresWrongSectionsAndComments()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_ini_read_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var wrongPath = Path.Combine(root, "wrong.ini");
            File.WriteAllLines(wrongPath, new[]
            {
                "Locale=vi",
                "[Other]",
                "Width=1600",
                "Height=900",
                "Windowed=0",
                "SoundVolume=2",
                "MusicVolume=4",
                "Locale=vi",
                "EnhancedLighting=0",
                "DynamicLights=0",
                "PostProcessing=0",
                "[Window]",
                "; Width=800",
                "# Windowed=1",
                "SoundVolume=9",
                "[Audio]",
                "Width=1024",
                "Locale=vi",
                "[Render]",
                "; EnhancedLighting=0",
                "# PostProcessing=0",
            });

            var wrong = ClientSettingsDialog.ReadIniOverrides(wrongPath);
            Assert.That(wrong.Width, Is.Null);
            Assert.That(wrong.Height, Is.Null);
            Assert.That(wrong.Windowed, Is.Null);
            Assert.That(wrong.SoundVolume, Is.Null);
            Assert.That(wrong.MusicVolume, Is.Null);
            Assert.That(wrong.Locale, Is.Null);
            Assert.That(wrong.EnhancedLighting, Is.Null);
            Assert.That(wrong.DynamicLights, Is.Null);
            Assert.That(wrong.PostProcessing, Is.Null);

            var validPath = Path.Combine(root, "valid.ini");
            File.WriteAllLines(validPath, new[]
            {
                "[window]",
                "Width = 1920",
                "Height = 1080",
                "Windowed = true",
                "[audio]",
                "SoundVolume = 7",
                "MusicVolume = 0",
                "[ui]",
                "Locale = vi",
                "[render]",
                "EnhancedLighting = 1",
                "DynamicLights = 0",
                "PostProcessing = 1",
            });

            var valid = ClientSettingsDialog.ReadIniOverrides(validPath);
            Assert.That(valid.Width, Is.EqualTo(1920));
            Assert.That(valid.Height, Is.EqualTo(1080));
            Assert.That(valid.Windowed, Is.True);
            Assert.That(valid.SoundVolume, Is.EqualTo(7));
            Assert.That(valid.MusicVolume, Is.EqualTo(0));
            Assert.That(valid.Locale, Is.EqualTo("vi"));
            Assert.That(valid.EnhancedLighting, Is.True);
            Assert.That(valid.DynamicLights, Is.False);
            Assert.That(valid.PostProcessing, Is.True);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that the seeded default <c>1280x720</c> resolution exists in
    /// <see cref="LauncherSettings.DefaultResolutions"/> (without shifting legacy indices 0..10)
    /// and that lookup uses exact caption matching.
    /// </summary>
    [Test]
    public void DefaultResolutions_Includes1280x720_AndUsesExactMatch()
    {
        Assert.That(LauncherSettings.DefaultResolutions[0].Caption, Is.EqualTo("640x480"));
        Assert.That(LauncherSettings.DefaultResolutions[9].Caption, Is.EqualTo("1920x1080"));
        Assert.That(LauncherSettings.DefaultResolutions[10].Caption, Is.EqualTo("2560x1440"));
        var idx1280x720 = ClientSettingsDialog.FindResolutionIndex(1280, 720);
        Assert.That(idx1280x720, Is.EqualTo(11));
        Assert.That(LauncherSettings.DefaultResolutions[idx1280x720].Caption, Is.EqualTo("1280x720"));

        // Substring collisions must NOT match.
        Assert.That(ClientSettingsDialog.FindResolutionIndex(600, 900), Is.EqualTo(-1));
        Assert.That(ClientSettingsDialog.FindResolutionIndex(1600, 120), Is.EqualTo(-1));
        Assert.That(ClientSettingsDialog.FindResolutionIndex(800, 60), Is.EqualTo(-1));
    }

    /// <summary>
    /// Verifies that <see cref="LauncherPaths.EnsureUserConfigSeeded"/> falls back to defaults when
    /// the legacy <c>config.ini</c> is locked or exceeds <see cref="LauncherPaths.MaxConfigCopyBytes"/>,
    /// and rejects relative or control-character explicit target paths.
    /// </summary>
    [Test]
    public void EnsureUserConfigSeeded_FallsBackOnLockedOrHugeLegacy_AndValidatesTargetPath()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_seed_guard_{Guid.NewGuid():N}");
        try
        {
            var hugeLegacyDir = Path.Combine(root, "huge");
            Directory.CreateDirectory(hugeLegacyDir);
            File.WriteAllBytes(Path.Combine(hugeLegacyDir, "config.ini"), new byte[LauncherPaths.MaxConfigCopyBytes + 1]);

            var hugeTarget = Path.Combine(root, "out-huge", "config.ini");
            LauncherPaths.EnsureUserConfigSeeded(hugeLegacyDir, hugeTarget);
            Assert.That(File.ReadAllText(hugeTarget), Does.Contain("Width=1280"));

            var lockedLegacyDir = Path.Combine(root, "locked");
            Directory.CreateDirectory(lockedLegacyDir);
            var lockedLegacyPath = Path.Combine(lockedLegacyDir, "config.ini");
            File.WriteAllText(lockedLegacyPath, "[Window]\nWidth=1600\n");
            var lockedTarget = Path.Combine(root, "out-locked", "config.ini");
            using (var exclusive = new FileStream(lockedLegacyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                LauncherPaths.EnsureUserConfigSeeded(lockedLegacyDir, lockedTarget);
            }

            Assert.That(File.ReadAllText(lockedTarget), Does.Contain("Width=1280"));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(lockedTarget)!, "*.tmp"), Is.Empty);

            Assert.That(
                () => LauncherPaths.EnsureUserConfigSeeded(null, "relative/config.ini"),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => LauncherPaths.EnsureUserConfigSeeded(null, Path.Combine(root, "bad\0.ini")),
                Throws.InstanceOf<ArgumentException>());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientSettingsDialog.ApplyIniUpdates"/> rejects injection characters
    /// and serializes concurrent writes cleanly.
    /// </summary>
    [Test]
    public void ApplyIniUpdates_RejectsInjectionChars_AndSerializesConcurrentWrites()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_ini_sec_guard_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var iniPath = Path.Combine(root, "config.ini");

            Assert.That(
                () => ClientSettingsDialog.ApplyIniUpdates(
                    iniPath,
                    new Dictionary<string, (string, string)> { ["Key"] = ("Window", "1\nInjected=1") }),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => ClientSettingsDialog.ApplyIniUpdates(
                    iniPath,
                    new Dictionary<string, (string, string)> { ["Bad=Key"] = ("Window", "1") }),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => ClientSettingsDialog.ApplyIniUpdates(
                    iniPath,
                    new Dictionary<string, (string, string)> { ["Key"] = ("Window]\r\n[Evil", "1") }),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => ClientSettingsDialog.ApplyIniUpdates(
                    iniPath,
                    new Dictionary<string, (string, string)> { ["Key\0"] = ("Window", "1") }),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => ClientSettingsDialog.ApplyIniUpdates(
                    "relative/config.ini",
                    new Dictionary<string, (string, string)> { ["Width"] = ("Window", "1280") }),
                Throws.InstanceOf<ArgumentException>());

            // Concurrent updates to distinct keys must all survive.
            const int workers = 8;
            using var gate = new Barrier(workers);
            var tasks = Enumerable.Range(0, workers).Select(i => Task.Factory.StartNew(() =>
            {
                gate.SignalAndWait();
                ClientSettingsDialog.ApplyIniUpdates(
                    iniPath,
                    new Dictionary<string, (string, string)> { [$"Key{i}"] = ("Custom", i.ToString()) });
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

            Task.WhenAll(tasks).GetAwaiter().GetResult();
            var content = File.ReadAllText(iniPath);
            for (var i = 0; i < workers; i++)
            {
                Assert.That(content, Does.Contain($"Key{i}={i}"));
            }

            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientSettingsDialog.SaveIniOverrides"/> surfaces a localized EN/VI
    /// warning instead of silently swallowing write failures.
    /// </summary>
    [Test]
    public void ClientSettingsDialog_SaveIniOverrides_ShowsLocalizedWarningOnReadOnlyFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_save_warn_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "config.ini");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(iniPath, "[Window]\nWidth=1280\nHeight=720\nWindowed=1\n");
            File.SetAttributes(iniPath, FileAttributes.ReadOnly);

            foreach (var lang in new[] { "en", "vi" })
            {
                using var dialog = new ClientSettingsDialog(lang, configPath: iniPath, legacyClientDir: root);
                string? capturedTitle = null;
                string? capturedMessage = null;
                dialog.WarningNotifier = (msg, title) =>
                {
                    capturedMessage = msg;
                    capturedTitle = title;
                };

                var saved = dialog.SaveIniOverrides();
                Assert.That(saved, Is.False);
                Assert.That(capturedTitle, Is.EqualTo(LauncherLocalization.Get("SettingsSaveWarningTitle", lang)));
                Assert.That(capturedMessage, Is.Not.Null.And.Not.Empty);
                Assert.That(dialog.LastSaveWarningForTests, Is.EqualTo(capturedMessage));
            }
        }
        finally
        {
            if (File.Exists(iniPath))
            {
                File.SetAttributes(iniPath, FileAttributes.Normal);
            }

            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies that <see cref="ClientSettingsDialog.ResolveMusicVolumeToSave"/> preserves loaded
    /// music volume when only sound volume was set and never zeroes music unexpectedly.
    /// </summary>
    [Test]
    public void ResolveMusicVolumeToSave_PreservesIndependentMusicVolume()
    {
        Assert.That(ClientSettingsDialog.ResolveMusicVolumeToSave(false, 8, 7, false), Is.EqualTo(0));
        Assert.That(ClientSettingsDialog.ResolveMusicVolumeToSave(true, 0, 7, false), Is.EqualTo(7));
        Assert.That(ClientSettingsDialog.ResolveMusicVolumeToSave(true, 3, 8, false), Is.EqualTo(8));
        Assert.That(ClientSettingsDialog.ResolveMusicVolumeToSave(true, 6, 8, true), Is.EqualTo(6));
        Assert.That(ClientSettingsDialog.ResolveMusicVolumeToSave(true, 0, null, false), Is.EqualTo(5));
    }

    /// <summary>
    /// Verifies that <see cref="ServerCatalog.DefaultPath"/> follows <see cref="LauncherPaths.TryGetUserDataDirectory"/>
    /// when <c>LOCALAPPDATA</c> is overridden and falls back without throwing when unset.
    /// </summary>
    [Test]
    public void ServerCatalogDefaultPath_MatchesLauncherPathsUserDataDirectory()
    {
        var previous = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var customBase = Path.Combine(Path.GetTempPath(), $"hnmo_local_{Guid.NewGuid():N}");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", customBase);
            Assert.That(ServerCatalog.DefaultPath, Is.EqualTo(Path.Combine(customBase, "HNMO", "servers.json")));
            Assert.That(LauncherPaths.ServersCatalogPath, Is.EqualTo(ServerCatalog.DefaultPath));

            Environment.SetEnvironmentVariable("LOCALAPPDATA", string.Empty);
            Assert.That(() => ServerCatalog.DefaultPath, Throws.Nothing);
            Assert.That(() => new DpapiCredentialStore(), Throws.Nothing);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", previous);
        }
    }

    /// <summary>
    /// Verifies that <see cref="ProblemReporter.ResolveSafeServerInfo"/> prefers
    /// <see cref="SavedServerEntry.SelectedSeason"/> over stale <see cref="SavedServerEntry.LastPlayedSeason"/>,
    /// sanitizes season keys to <c>[a-z0-9_-]{1,32}</c>, and breaks timestamp ties deterministically.
    /// </summary>
    [Test]
    public void ProblemReporter_PrefersSelectedSeason_SanitizesSeason_AndBreaksTiesDeterministically()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_rep_season_{Guid.NewGuid():N}");
        try
        {
            var clientDir = Path.Combine(root, "client");
            Directory.CreateDirectory(clientDir);
            var catalogPath = Path.Combine(root, "servers.json");
            var sameTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

            ServerCatalog.Save(
                new[]
                {
                    new SavedServerEntry
                    {
                        ServerId = "srv-b",
                        Name = "Realm B",
                        Host = "b.example",
                        SelectedSeason = "S9_BETA",
                        LastPlayedSeason = "s6",
                        LastPlayedUtc = sameTime,
                    },
                    new SavedServerEntry
                    {
                        ServerId = "srv-a",
                        Name = "Realm A",
                        Host = "a.example",
                        SelectedSeason = "S9",
                        LastPlayedSeason = "s6",
                        LastPlayedUtc = sameTime,
                    },
                },
                catalogPath);

            var (season, serverName) = ProblemReporter.ResolveSafeServerInfo(clientDir, catalogPath);
            Assert.That(serverName, Is.EqualTo("Realm A"));
            Assert.That(season, Is.EqualTo("s9"));

            Assert.That(ProblemReporter.SanitizeSeasonKey("  S6-Main_1 "), Is.EqualTo("s6-main_1"));
            Assert.That(ProblemReporter.SanitizeSeasonKey("../s9;drop"), Is.Null);
            Assert.That(ProblemReporter.SanitizeSeasonKey(new string('a', 33)), Is.Null);
            Assert.That(ProblemReporter.SanitizeSeasonKey("   "), Is.Null);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
