// <copyright file="LauncherPathsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;
using System.Text.Json;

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
}
