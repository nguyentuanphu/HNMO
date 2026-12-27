// <copyright file="LauncherPathsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;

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
        Assert.That(LauncherPaths.ServersCatalogPath, Is.EqualTo(Path.Combine(LauncherPaths.UserDataDirectory, "servers.json")));
        Assert.That(LauncherPaths.CredentialsPath, Is.EqualTo(Path.Combine(LauncherPaths.UserDataDirectory, "creds.json")));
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
    /// Verifies that <see cref="ClientSettingsDialog"/> surfaces a localized EN/VI
    /// warning instead of silently swallowing write failures.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void ClientSettingsDialog_SaveIniOverrides_ShowsLocalizedWarningOnReadOnlyFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_save_warn_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "client.ini");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(iniPath, "[Window]\nWidth=1280\nHeight=720\nWindowed=1\n");
            File.SetAttributes(iniPath, FileAttributes.ReadOnly);

            foreach (var lang in new[] { "en", "vi" })
            {
                using var dialog = new ClientSettingsDialog(lang, iniPath);
                string? capturedTitle = null;
                string? capturedMessage = null;
                dialog.WarningNotifier = (msg, title) =>
                {
                    capturedMessage = msg;
                    capturedTitle = title;
                };

                var saved = dialog.SaveIniOverridesForTests();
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
    /// Saving one change keeps the player's own resolution and graphics switches, which no entry of the lists stands for.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void ClientSettingsDialog_KeepsWhatWasNotChanged()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_dialog_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "client.ini");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(
                iniPath,
                "[Window]\nWidth=3440\nHeight=1440\n[Audio]\nSoundVolume=6\nMusicVolume=2\n[Render]\nEnhancedLighting=1\nDynamicLights=0\nPostProcessing=1\n");

            using var dialog = new ClientSettingsDialog("en", iniPath);
            Assert.That(dialog.SelectedResolutionForTests, Is.EqualTo("3440x1440"));
            dialog.SoundVolumeValueForTests = 9;
            Assert.That(dialog.SaveIniOverridesForTests(), Is.True);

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

    /// <summary>
    /// Settings which could not be read when the window opened are not replaced by the defaults it shows then. The
    /// first try to save shows the player's settings, the second one saves.
    /// </summary>
    [Test]
    [Apartment(ApartmentState.STA)]
    public void ClientSettingsDialog_KeepsSettingsWhichWereBusyWhenItOpened()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_dialog_busy_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "client.ini");
        const string settings = "[Window]\nWidth=3440\nHeight=1440\n[Audio]\nSoundVolume=6\nMusicVolume=2\n";
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(iniPath, settings);

            ClientSettingsDialog dialog;
            using (new FileStream(iniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                dialog = new ClientSettingsDialog("en", iniPath);
            }

            using (dialog)
            {
                var warnings = 0;
                dialog.WarningNotifier = (_, _) => warnings++;
                Assert.That(dialog.SaveIniOverridesForTests(), Is.False);
                Assert.That(warnings, Is.EqualTo(1));
                Assert.That(File.ReadAllText(iniPath), Is.EqualTo(settings));
                Assert.That(dialog.SelectedResolutionForTests, Is.EqualTo("3440x1440"));

                Assert.That(dialog.SaveIniOverridesForTests(), Is.True);
                Assert.That(
                    File.ReadAllLines(iniPath),
                    Is.SupersetOf(new[] { "Width=3440", "Height=1440", "SoundVolume=6", "MusicVolume=2" }));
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

    /// <summary>A damaged file with saved logins is kept as a copy when a login is saved; forgetting a login changes nothing.</summary>
    [Test]
    public void DpapiCredentialStore_KeepsDamagedFileAside()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_creds_damaged_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "creds.json");
            const string damaged = "{\"first\":\"AQAAANCM";
            File.WriteAllText(path, damaged);

            var store = new DpapiCredentialStore(path);
            store.Clear("first");
            Assert.That(File.ReadAllText(path), Is.EqualTo(damaged));

            store.Save("second", "bob", "Secret-2");
            Assert.That(store.TryLoad("second", out _, out _), Is.True);
            Assert.That(File.ReadAllText(Directory.GetFiles(root, "creds.json.*.bak").Single()), Is.EqualTo(damaged));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The settings window stays open when its OK button could not save.</summary>
    /// <param name="busyAtOpen">True for a file which was busy when the window opened, false for a read-only one.</param>
    [Test]
    [Apartment(ApartmentState.STA)]
    [TestCase(true)]
    [TestCase(false)]
    public void ClientSettingsDialog_OkButtonStaysOpenWhenSavingFailed(bool busyAtOpen)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_dialog_ok_{Guid.NewGuid():N}");
        var iniPath = Path.Combine(root, "client.ini");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(iniPath, "[Window]\nWidth=3440\nHeight=1440\n");
            ClientSettingsDialog dialog;
            using (busyAtOpen ? new FileStream(iniPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
            {
                dialog = new ClientSettingsDialog("en", iniPath);
            }

            if (!busyAtOpen)
            {
                File.SetAttributes(iniPath, FileAttributes.ReadOnly);
            }

            using (dialog)
            {
                var warnings = 0;
                var afterClick = DialogResult.Abort;
                dialog.WarningNotifier = (_, _) => warnings++;
                dialog.SavesRegistry = false;
                dialog.Shown += (_, _) => dialog.BeginInvoke(() =>
                {
                    ((Button)dialog.AcceptButton!).PerformClick();
                    afterClick = dialog.DialogResult;
                    dialog.DialogResult = DialogResult.Cancel;
                });
                dialog.ShowDialog();
                Assert.Multiple(() =>
                {
                    Assert.That(warnings, Is.EqualTo(1));
                    Assert.That(afterClick, Is.EqualTo(DialogResult.None));
                });
            }
        }
        finally
        {
            File.SetAttributes(iniPath, FileAttributes.Normal);
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A server list which was busy when it was read is joined with the new one by the next saves.</summary>
    [Test]
    public void ServerCatalog_JoinsListWhichWasBusy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_servers_busy_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "servers.json");
            ServerCatalog.Save([new SavedServerEntry { Name = "Old", Host = "old.example" }], path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(ServerCatalog.Load(path), Is.Empty);
            }

            var entries = new List<SavedServerEntry> { new() { Name = "New", Host = "new.example" } };
            ServerCatalog.Save(entries, path);
            ServerCatalog.Save(entries, path);
            Assert.That(ServerCatalog.Load(path).Select(e => e.Host), Is.EquivalentTo(new[] { "old.example", "new.example" }));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A server which is in the busy list and in the new one stays one card and keeps what was saved.</summary>
    /// <param name="newId">The id of the new entry.</param>
    [TestCase("srv1")]
    [TestCase("")]
    public void ServerCatalog_KeepsDetailsOfTheSameServer(string newId)
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo_servers_same_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "servers.json");
            var saved = new SavedServerEntry
            {
                ServerId = "srv1", Host = "play.example", Port = 44606, LastPlayedSeason = "arena", LastPlayedUtc = DateTimeOffset.UnixEpoch,
                Seasons = [new() { Id = "s6", Port = 44406 }, new() { Id = "arena", Port = 44606 }],
            };
            ServerCatalog.Save([saved], path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(ServerCatalog.Load(path), Is.Empty);
            }

            ServerCatalog.Save(new List<SavedServerEntry> { new() { ServerId = newId, Name = "New", Host = "play.example" } }, path);
            var entry = ServerCatalog.Load(path).Single();
            Assert.That((entry.ServerId, entry.Name, entry.Port, entry.LastPlayedSeason), Is.EqualTo(("srv1", "New", 44406, "arena")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Empty places in the list don't stop the launcher, and values of a newer launcher stay.</summary>
    [Test]
    public void ServerCatalog_SkipsEmptyEntriesAndKeepsUnknownValues()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo_servers_null_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """[null, {"Host": null}, {"Name": "A", "Host": "a.example", "later": {"x": 1}}]""");
            var servers = ServerCatalog.Load(path);
            Assert.That(servers.Select(s => s.Host), Is.EqualTo(new[] { "a.example" }));
            ServerCatalog.Save(servers, path);
            Assert.That(File.ReadAllText(path), Does.Contain("\"later\""));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Every message about starting the game and saving exists in English and Vietnamese.</summary>
    /// <param name="key">The text.</param>
    [TestCase("SettingsSaveWarningTitle")]
    [TestCase("SettingsSaveWarningBody")]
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
        var previousOverride = ServerCatalog.UserDataDirectoryOverrideForTests;
        var previousTestEnv = Environment.GetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar);
        var customBase = Path.Combine(Path.GetTempPath(), $"hnmo_local_{Guid.NewGuid():N}");
        try
        {
            ServerCatalog.UserDataDirectoryOverrideForTests = null;
            Environment.SetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar, null);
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
            ServerCatalog.UserDataDirectoryOverrideForTests = previousOverride;
            Environment.SetEnvironmentVariable(ServerCatalog.TestUserDataDirectoryEnvVar, previousTestEnv);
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
