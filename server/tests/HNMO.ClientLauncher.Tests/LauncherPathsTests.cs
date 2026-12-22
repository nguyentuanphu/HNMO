// <copyright file="LauncherPathsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Tests for per-user config ownership (<see cref="LauncherPaths"/>), the settings dialog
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
    /// Verifies that <see cref="ClientSettingsDialog.SaveIniOverrides"/> surfaces a localized EN/VI
    /// warning instead of silently swallowing write failures.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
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
    /// The dialog takes over an older install's settings, and saving one change keeps the player's own resolution and
    /// graphics switches, which no entry of the lists stands for.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void ClientSettingsDialog_TakesOldInstallOver_AndKeepsWhatWasNotChanged()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_dialog_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "user", "config.ini");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(
                Path.Combine(root, "config.ini"),
                "[Window]\nWidth=3440\nHeight=1440\n[Audio]\nSoundVolume=6\nMusicVolume=2\n[Render]\nEnhancedLighting=1\nDynamicLights=0\nPostProcessing=1\n");

            using var dialog = new ClientSettingsDialog("en", configPath: iniPath, legacyClientDir: root);
            Assert.That(dialog.SelectedResolutionForTests, Is.EqualTo("3440x1440"));
            dialog.SoundVolumeValueForTests = 9;
            Assert.That(dialog.SaveIniOverrides(), Is.True);

            var lines = File.ReadAllLines(iniPath);
            Assert.That(lines, Is.SupersetOf(new[]
            {
                "Width=3440", "Height=1440", "SoundVolume=9", "MusicVolume=2", "EnhancedLighting=1", "DynamicLights=0", "PostProcessing=1",
            }));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>While another program holds the old install's settings, the dialog says so instead of saving over them.</summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void ClientSettingsDialog_DoesNotReplaceBusyOldSettings()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_dialog_busy_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "user", "config.ini");
        try
        {
            Directory.CreateDirectory(root);
            var old = Path.Combine(root, "config.ini");
            File.WriteAllText(old, "[Window]\nWidth=1600\nHeight=900\n");
            foreach (var language in new[] { "en", "vi" })
            {
                using var busy = new FileStream(old, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                using var dialog = new ClientSettingsDialog(language, configPath: iniPath, legacyClientDir: root);
                var warning = string.Empty;
                dialog.WarningNotifier = (message, _) => warning = message;
                Assert.That(dialog.SaveIniOverrides(), Is.False);
                Assert.That(warning, Does.Contain(LauncherLocalization.Get("SettingsOldFileBusy", language)));
                Assert.That(File.Exists(iniPath), Is.False);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A busy file with saved logins is never replaced: the other servers' logins are in it.</summary>
    [Test]
    public void DpapiCredentialStore_LeavesBusyFileAlone()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_creds_busy_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "creds.json");
            var store = new DpapiCredentialStore(path);
            store.Save("first", "alice", "Secret-1");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(() => store.Save("second", "bob", "Secret-2"), Throws.InstanceOf<IOException>());
            }

            store.Save("second", "bob", "Secret-2");
            Assert.That(store.TryLoad("FIRST", out var user, out _), Is.True);
            Assert.That(user, Is.EqualTo("alice"));
            Assert.That(store.TryLoad("second", out _, out _), Is.True);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Every message about starting the game and saving exists in English and Vietnamese.</summary>
    /// <param name="key">The text.</param>
    [TestCase("SettingsOldFileBusy")]
    [TestCase("ServersSaveFailed")]
    [TestCase("LoginSaveFailed")]
    [TestCase("LaunchErrorTitle")]
    [TestCase("LaunchNoHost")]
    [TestCase("LaunchNoGame")]
    [TestCase("LaunchBadHost")]
    [TestCase("LaunchUnknownHost")]
    public void NewTextsExistInBothLanguages(string key)
    {
        var english = LauncherLocalization.Get(key, "en");
        var vietnamese = LauncherLocalization.Get(key, "vi");
        Assert.That(english, Is.Not.EqualTo(key).And.Not.Empty);
        Assert.That(vietnamese, Is.Not.EqualTo(english).And.Not.Empty);
        Assert.That(vietnamese.Contains("{0}", StringComparison.Ordinal), Is.EqualTo(english.Contains("{0}", StringComparison.Ordinal)));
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
