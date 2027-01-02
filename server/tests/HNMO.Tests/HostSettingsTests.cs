// <copyright file="HostSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.Interfaces;

/// <summary>
/// Unit tests for <see cref="HostSettingsStore"/> and <see cref="HostSettingsValidator"/>.
/// </summary>
[TestFixture]
public class HostSettingsTests
{
    private string _tempDir = string.Empty;

    /// <summary>
    /// Creates a temporary directory for each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-host-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>
    /// Deletes the temporary directory after each test.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that migrating from legacy <c>appsettings.json</c> and <c>ConnectionSettings.xml</c>
    /// preserves existing values and writes <c>hnmo-settings.json</c>.
    /// </summary>
    [Test]
    public void LoadOrMigrateReadsLegacyFilesAndPersistsJson()
    {
        var appSettingsPath = Path.Combine(this._tempDir, "appsettings.json");
        File.WriteAllText(appSettingsPath, """
            {
              "Urls": "http://0.0.0.0:9090",
              "HNMO": { "WebRoot": "www", "DataPath": "../GameData", "VendorPath": "libs" },
              "Relay": { "AllowedHosts": [ "10.0.0.5" ], "AllowLoopback": false, "ConnectTimeoutSeconds": 15 },
              "Launcher": {
                "Enabled": true,
                "DatabasePort": 55444,
                "DatabasePassword": "secret-legacy-password",
                "AdminUrl": "http://127.0.0.1:8195",
                "ConnectServerPort": 44416,
                "OpenBrowserUrl": "https://play.example.com/"
              }
            }
            """);

        var xmlPath = Path.Combine(this._tempDir, "ConnectionSettings.xml");
        File.WriteAllText(xmlPath, """
            <?xml version="1.0" encoding="utf-8"?>
            <ConnectionSettings xmlns="https://github.com/nguyentuanphu/HNMO/ConnectionSettings">
              <Connections>
                <ConnectionSetting>
                  <ContextTypeName>HNMO.Persistence.EntityFramework.EntityContext</ContextTypeName>
                  <ConnectionString>Server=127.0.0.1;Port=55444;Database=hnmo_custom;User Id=hnmo_user;Password=xml-pw;</ConnectionString>
                </ConnectionSetting>
              </Connections>
            </ConnectionSettings>
            """);

        var targetPath = Path.Combine(this._tempDir, "save", "hnmo-settings.json");
        var loaded = HostSettingsStore.LoadOrMigrate(targetPath, appSettingsPath, xmlPath);

        Assert.That(File.Exists(targetPath), Is.True);
        Assert.That(loaded.WebPort, Is.EqualTo(9090));
        Assert.That(loaded.AdminPort, Is.EqualTo(8195));
        Assert.That(loaded.ConnectServerPort, Is.EqualTo(44416));
        Assert.That(loaded.DatabasePort, Is.EqualTo(55444));
        Assert.That(loaded.PublicAddress, Is.EqualTo("play.example.com"));
        Assert.That(loaded.WebRoot, Is.EqualTo("www"));
        Assert.That(loaded.DataPath, Is.EqualTo("../GameData"));
        Assert.That(loaded.VendorPath, Is.EqualTo("libs"));
        Assert.That(loaded.RelayAllowLoopback, Is.False);
        Assert.That(loaded.RelayConnectTimeoutSeconds, Is.EqualTo(15));
        Assert.That(loaded.LauncherEnabled, Is.True);
        Assert.That(loaded.DatabaseName, Is.EqualTo("hnmo_custom"));
        Assert.That(loaded.DatabaseUser, Is.EqualTo("hnmo_user"));
        Assert.That(loaded.DatabasePassword, Is.EqualTo("xml-pw"));
    }

    /// <summary>
    /// Verifies that validation catches out-of-range ports, duplicate ports, and invalid URLs.
    /// </summary>
    [Test]
    public void ValidatorDetectsInvalidPortsAndUrls()
    {
        var settings = new HostSettings
        {
            WebPort = 8080,
            AdminPort = 8080,
            ConnectServerPort = 70000,
            DatabasePort = 0,
            OpenBrowserUrl = "not-a-url",
            RelayConnectTimeoutSeconds = 0,
            ConnectionIdleTimeoutSeconds = 2,
        };

        var errors = HostSettingsValidator.Validate(settings);
        Assert.That(errors.Any(e => e.Contains("8080", StringComparison.Ordinal)), Is.True);
        Assert.That(errors.Any(e => e.Contains("ConnectServerPort", StringComparison.Ordinal)), Is.True);
        Assert.That(errors.Any(e => e.Contains("DatabasePort", StringComparison.Ordinal)), Is.True);
        Assert.That(errors.Any(e => e.Contains("OpenBrowserUrl", StringComparison.Ordinal)), Is.True);
        Assert.That(errors.Any(e => e.Contains("RelayConnectTimeoutSeconds", StringComparison.Ordinal)), Is.True);
        Assert.That(errors.Any(e => e.Contains("ConnectionIdleTimeoutSeconds", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>
    /// Verifies that default settings pass validation.
    /// </summary>
    [Test]
    public void DefaultSettingsAreValid()
    {
        var errors = HostSettingsValidator.Validate(new HostSettings());
        Assert.That(errors, Is.Empty);
    }

    /// <summary>
    /// Folder paths must stay inside the HNMO folder and the server program must be a bare name: the admin panel
    /// can be reached from the website, and these paths decide where files are written and what is started.
    /// </summary>
    [Test]
    public void PathsOutsideTheHnmoFolderAreRefused()
    {
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("../save"), Is.True);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("license.hnmo"), Is.True);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("../postgres/bin"), Is.True);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("../../outside"), Is.False);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("a/../../../etc"), Is.False);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("/etc/cron.d"), Is.False);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("C:\\Windows"), Is.False);
        Assert.That(HostSettingsValidator.IsInsideInstallFolder(string.Empty), Is.False);

        var settings = new HostSettings { PostgresPath = "/usr/bin", ServerProgram = "../evil", LicenseFilePath = "../../x.hnmo" };
        var errors = HostSettingsValidator.Validate(settings, checkPortAvailability: false);
        Assert.That(errors, Has.Some.Contains(nameof(HostSettings.PostgresPath)));
        Assert.That(errors, Has.Some.Contains(nameof(HostSettings.ServerProgram)));
        Assert.That(errors, Has.Some.Contains(nameof(HostSettings.LicenseFilePath)));
    }

    /// <summary>
    /// Verifies canonical system PostgreSQL bin paths written by unbundled Linux/macOS packages
    /// (for example <c>/usr/lib/postgresql/16/bin</c>) pass <see cref="HostSettingsValidator.IsValidPostgresPath"/>
    /// and <see cref="HostSettingsValidator.Validate"/> while <see cref="HostSettingsValidator.IsInsideInstallFolder"/>
    /// stays strict and unsafe directories such as <c>/usr/bin</c> remain rejected in EN and VI.
    /// </summary>
    [Test]
    public void UnbundledSystemPostgresPathsAreAllowedWithoutWeakeningInstallFolderGuard()
    {
        Assert.That(HostSettingsValidator.IsInsideInstallFolder("/usr/lib/postgresql/16/bin"), Is.False);

        foreach (var allowed in new[]
        {
            "../postgres/bin",
            "postgres/bin",
            "/usr/lib/postgresql/16/bin",
            " /usr/lib/postgresql/16/bin ",
            "/usr/lib/postgresql/17/bin/",
            "/usr/lib/postgresql/15.4/bin",
            "/usr/pgsql-16/bin",
            "/opt/homebrew/opt/postgresql@16/bin",
            "/usr/local/opt/postgresql/bin",
            "/Applications/Postgres.app/Contents/Versions/latest/bin",
            "/Applications/Postgres.app/Contents/Versions/16/bin",
        })
        {
            Assert.That(HostSettingsValidator.IsValidPostgresPath(allowed), Is.True, allowed);
        }

        foreach (var blocked in new[]
        {
            string.Empty,
            "../../outside",
            "/usr/bin",
            "/usr/lib/postgresql",
            "/usr/lib/postgresql/16/bin/../../bin",
            "/usr/lib/postgresql/latest/bin",
            "/etc/cron.d",
            "/var/lib/postgresql/16/bin",
            "/usr/lib/postgresql/16/bin\0",
        })
        {
            Assert.That(HostSettingsValidator.IsValidPostgresPath(blocked), Is.False, blocked);
        }

        var unbundled = new HostSettings { PostgresPath = "/usr/lib/postgresql/16/bin" };
        Assert.That(HostSettingsValidator.Validate(unbundled, checkPortAvailability: false), Is.Empty);

        var unsafePath = new HostSettings { PostgresPath = "/usr/bin" };
        var enErrors = HostSettingsValidator.Validate(unsafePath, checkPortAvailability: false, null, false, vietnamese: false);
        Assert.That(enErrors, Has.Some.Contains(nameof(HostSettings.PostgresPath)));

        var viErrors = HostSettingsValidator.Validate(unsafePath, checkPortAvailability: false, null, false, vietnamese: true);
        Assert.That(viErrors, Has.Some.Contains("Thư mục PostgreSQL (PostgresPath)"));
    }

    /// <summary>
    /// The gateway mode's address: empty (the local default), "public", an IPv4 address or a DNS name; no URL, port
    /// or IPv6. The refresh is 0 (off) or 30 to 86400 seconds. Old settings files without the keys load the defaults.
    /// </summary>
    [Test]
    public void GameAddressValuesAreChecked()
    {
        foreach (var good in new[] { string.Empty, " ", "public", "PUBLIC", "play.example.com", "203.0.113.10", "localhost" })
        {
            Assert.That(HostSettingsValidator.IsValidGameAddress(good), Is.True, good);
        }

        foreach (var bad in new[] { "http://play.example.com", "play.example.com:44406", "2001:db8::1", "203.0.113", "a b", new string('a', 254) })
        {
            Assert.That(HostSettingsValidator.IsValidGameAddress(bad), Is.False, bad);
        }

        var settings = new HostSettings { GameAddress = "http://x", GameAddressRefreshSeconds = 10 };
        var errors = HostSettingsValidator.Validate(settings);
        Assert.That(errors, Has.Some.Contains(nameof(HostSettings.GameAddress)));
        Assert.That(errors, Has.Some.Contains(nameof(HostSettings.GameAddressRefreshSeconds)));

        Assert.That(HostSettingsValidator.Validate(new HostSettings { GameAddress = "public", GameAddressRefreshSeconds = 0 }), Is.Empty);

        var path = Path.Combine(this._tempDir, "hnmo-settings.json");
        File.WriteAllText(path, "{ \"WebPort\": 8080 }");
        var loaded = HostSettingsStore.TryLoad(path);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.GameAddress, Is.Empty);
        Assert.That(loaded.GameAddressRefreshSeconds, Is.EqualTo(300));
        Assert.That(loaded.SeasonSixEnabled, Is.True);
    }

    /// <summary>
    /// Enforces Season and Arena rules: S6.3 solo valid, S9 solo valid, S6.3+S9 valid, Arena requires one other season (S6.3, S9, or Classic), and at least one playable season stays on.
    /// </summary>
    [TestCase(true, false, false, true, null)]
    [TestCase(false, true, false, true, null)]
    [TestCase(true, true, false, true, null)]
    [TestCase(true, true, true, true, null)]
    [TestCase(true, false, true, true, null)]
    [TestCase(false, true, true, true, null)]
    [TestCase(false, false, false, false, "Enable at least one playable season")]
    [TestCase(false, false, true, false, "Arena needs one other season on: Season 6.3, Season 9 or Classic.")]
    public void SeasonAndArenaCombinationsAreEnforcedInEnglishAndVietnamese(
        bool s6,
        bool s9,
        bool arena,
        bool expectedValid,
        string? expectedEnglishFragment)
    {
        var prevCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var settings = new HostSettings
            {
                SeasonSixEnabled = s6,
                SeasonNineEnabled = s9,
                ArenaEnabled = arena,
            };

            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
            var enErrors = HostSettingsValidator.Validate(settings, isHubLinked: true);
            if (expectedValid)
            {
                Assert.That(enErrors, Is.Empty);
            }
            else
            {
                Assert.That(enErrors, Has.Some.Contains(expectedEnglishFragment!));
            }

            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("vi");
            var viErrors = HostSettingsValidator.Validate(settings, isHubLinked: true);
            Assert.That(viErrors.Count, Is.EqualTo(enErrors.Count));
            if (!expectedValid)
            {
                if (arena)
                {
                    Assert.That(viErrors, Has.Some.Contains("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));
                }
                else
                {
                    Assert.That(viErrors.Any(e => e.Contains("Arena", StringComparison.Ordinal) || e.Contains("season chính", StringComparison.Ordinal)), Is.True);
                }
            }

            if ((s6 && s9) || (arena && (s6 || s9)))
            {
                var unlinkedErrors = HostSettingsValidator.Validate(settings, isHubLinked: false);
                Assert.That(unlinkedErrors, Has.Some.Contains("HNMO Hub"));
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    /// <summary>
    /// Primary helpers route to Season 9 ports when Season 6.3 is disabled and Season 9 is enabled.
    /// </summary>
    [Test]
    public void PrimarySeasonHelpersFollowSeasonSixAndNineSwitches()
    {
        var s6Primary = new HostSettings { AdminPort = 8095, ConnectServerPort = 44406, SeasonSixEnabled = true, SeasonNineEnabled = true };
        Assert.Multiple(() =>
        {
            Assert.That(s6Primary.GetPrimarySeason(), Is.EqualTo(HnmoSeasonInstance.SeasonSix));
            Assert.That(s6Primary.GetPrimaryAdminPort(), Is.EqualTo(8095));
            Assert.That(s6Primary.GetPrimaryConnectServerPort(), Is.EqualTo(44406));
        });

        var s9Only = new HostSettings { AdminPort = 8095, ConnectServerPort = 44406, SeasonSixEnabled = false, SeasonNineEnabled = true };
        Assert.Multiple(() =>
        {
            Assert.That(s9Only.GetPrimarySeason(), Is.EqualTo(HnmoSeasonInstance.SeasonNine));
            Assert.That(s9Only.GetPrimaryAdminPort(), Is.EqualTo(8096));
            Assert.That(s9Only.GetPrimaryConnectServerPort(), Is.EqualTo(44506));
        });
    }

    /// <summary>
    /// Permits Classic-only configurations when <see cref="HnmoSeasonInstance.SupportsClassicStandalone"/> is
    /// <see langword="true"/>, preserves <see cref="HostSettings.ClassicEnabled"/> and unrecognized extension JSON
    /// across save/load round-trips, and still enforces Arena needs one other season and at-least-one-season rules.
    /// </summary>
    [Test]
    public void ClassicOnlyConfig_RefusedWithoutClassicRuntime_AllowedWhenCapabilityEnabled_PreservesJsonRoundTrip()
    {
        var path = Path.Combine(this._tempDir, "hnmo-classic-settings.json");
        File.WriteAllText(
            path,
            """
            {
              "SeasonSixEnabled": false,
              "SeasonNineEnabled": false,
              "ArenaEnabled": false,
              "ClassicEnabled": true,
              "FutureFeatureFlag": true
            }
            """);

        var loaded = HostSettingsStore.TryLoad(path);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(HnmoSeasonInstance.SupportsClassicStandalone, Is.True);
        Assert.That(loaded!.ClassicEnabled, Is.True);
        Assert.That(
            HostSettingsValidator.Validate(loaded),
            Is.Empty,
            "Classic-only must be permitted once Classic runtime support is enabled.");

        // Saving and reloading must keep both strongly-typed ClassicEnabled and unknown extension properties intact.
        var roundTripPath = Path.Combine(this._tempDir, "hnmo-classic-roundtrip.json");
        HostSettingsStore.Save(roundTripPath, loaded!);
        var roundTripped = HostSettingsStore.TryLoad(roundTripPath);
        Assert.That(roundTripped, Is.Not.Null);
        Assert.That(roundTripped!.ClassicEnabled, Is.True);
        Assert.That(roundTripped.ExtensionData?["FutureFeatureFlag"].GetBoolean(), Is.True);

        // Classic + Arena is allowed under i306 when Hub-linked, and blocked for unlinked hosts by the 1-season rule.
        loaded!.ArenaEnabled = true;
        Assert.That(HostSettingsValidator.Validate(loaded, isHubLinked: false), Has.Some.Contains("HNMO Hub"));
        Assert.That(HostSettingsValidator.Validate(loaded, isHubLinked: true), Is.Empty);

        // Turning every playable realm off (no S6, no S9, no Classic) must still be rejected.
        var allOff = new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = false };
        Assert.That(HostSettingsValidator.Validate(allOff), Has.Some.Contains("Enable at least one playable season"));
    }

    /// <summary>
    /// N4: Loading a legacy 1.0.7 settings file that saved <c>ArenaEnabled = true</c> with no other season (Season 6.3, Season 9, or Classic)
    /// must normalize <c>ArenaEnabled = false</c> in memory and expose a notice WITHOUT silently rewriting the file
    /// on disk until the host explicitly saves.
    /// </summary>
    [TestCase("""{"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ClassicEnabled":false,"ArenaEnabled":true}""")]
    public void LegacyOnePointSevenArenaEnabledWithDisabledSeason_DoesNotRewriteSilentlyAndRaisesNotice(string json)
    {
        var path = Path.Combine(this._tempDir, "hnmo-107-settings.json");
        File.WriteAllText(path, json);

        var loaded = HostSettingsStore.LoadOrMigrate(path, Path.Combine(this._tempDir, "missing-web.json"), Path.Combine(this._tempDir, "missing-conn.xml"));
        var diskAfterLoad = File.ReadAllText(path);

        Assert.Multiple(() =>
        {
            Assert.That(loaded.ArenaEnabled, Is.False, "Normalized safely in memory so saves/startup can proceed.");
            Assert.That(loaded.ArenaAutoDisabledOnLoad, Is.True, "N4: Must flag notice on loaded settings.");
            Assert.That(HostSettingsStore.HasPendingArenaAutoDisableNotice(path), Is.True, "N4: Disk check must report pending notice.");
            Assert.That(diskAfterLoad, Is.EqualTo(json), "N4: LoadOrMigrate must NEVER silently rewrite settings file on disk.");
            Assert.That(HostSettingsValidator.Validate(loaded), Has.Some.Contains("Enable at least one playable season"));
            Assert.That(HostSettingsValidator.Validate(loaded), Has.None.Contains("Arena needs one other season"));
        });

        HostSettingsStore.Save(path, loaded);
        var saved = HostSettingsStore.TryLoad(path);
        Assert.That(saved?.ArenaEnabled, Is.False);
        Assert.That(HostSettingsStore.HasPendingArenaAutoDisableNotice(path), Is.False, "N4: Pending notice clears after explicit save.");
    }

    /// <summary>
    /// Verifies legacy settings with Arena paired with Season 6.3 or Season 9 keep Arena enabled without raising the auto-disable notice.
    /// </summary>
    [TestCase("""{"SeasonSixEnabled":true,"ArenaEnabled":true}""")]
    [TestCase("""{"SeasonSixEnabled":false,"SeasonNineEnabled":true,"ArenaEnabled":true}""")]
    public void LegacyArenaEnabledWithOneOtherSeason_DoesNotRaiseAutoDisableNotice(string json)
    {
        var path = Path.Combine(this._tempDir, "hnmo-107-paired-arena.json");
        File.WriteAllText(path, json);

        var loaded = HostSettingsStore.LoadOrMigrate(path, Path.Combine(this._tempDir, "missing-web.json"), Path.Combine(this._tempDir, "missing-conn.xml"));
        Assert.Multiple(() =>
        {
            Assert.That(loaded.ArenaEnabled, Is.True);
            Assert.That(loaded.ArenaAutoDisabledOnLoad, Is.False);
            Assert.That(HostSettingsStore.HasPendingArenaAutoDisableNotice(path), Is.False);
            Assert.That(HostSettingsValidator.Validate(loaded, isHubLinked: true), Is.Empty);
        });
    }

    /// <summary>
    /// Verifies Classic-only primary helpers (<c>classic</c>, admin port <c>+3</c>, connect port <c>+300</c>),
    /// <see cref="HnmoSeasonInstance.SupportsClassicStandalone"/>, and <see cref="HostSettingsValidator"/> Classic-only acceptance.
    /// </summary>
    [Test]
    public void PrimarySeasonHelpersFollowSeasonSixNineAndClassicSwitches()
    {
        var classicOnly = new HostSettings
        {
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HostSettingsValidator.Validate(classicOnly), Is.Empty);
            Assert.That(classicOnly.GetPrimarySeason(), Is.EqualTo(HnmoSeasonInstance.Classic));
            Assert.That(classicOnly.GetPrimaryAdminPort(), Is.EqualTo(8098));
            Assert.That(classicOnly.GetPrimaryConnectServerPort(), Is.EqualTo(44706));
            Assert.That(HnmoSeasonInstance.IsEnabled(classicOnly, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(HnmoSeasonInstance.IsEnabled(classicOnly, HnmoSeasonInstance.Classic), Is.True);
        });
    }

    /// <summary>
    /// i306: Loading settings with Arena and Classic enabled (Season 6.3 and Season 9 off) must keep ArenaEnabled true,
    /// raise no auto-disable notice, and pass validation when Hub-linked.
    /// </summary>
    [Test]
    public void ArenaWithClassicOnly_PreservesArenaEnabledOnLoadAndValidatesWhenHubLinked()
    {
        var path = Path.Combine(this._tempDir, "hnmo-arena-classic.json");
        const string json = """{"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":true,"ClassicEnabled":true}""";
        File.WriteAllText(path, json);

        var loaded = HostSettingsStore.LoadOrMigrate(path, Path.Combine(this._tempDir, "missing-web.json"), Path.Combine(this._tempDir, "missing-conn.xml"));
        Assert.Multiple(() =>
        {
            Assert.That(loaded.ArenaEnabled, Is.True);
            Assert.That(loaded.ClassicEnabled, Is.True);
            Assert.That(loaded.ArenaAutoDisabledOnLoad, Is.False);
            Assert.That(HostSettingsStore.HasPendingArenaAutoDisableNotice(path), Is.False);
            Assert.That(HostSettingsValidator.Validate(loaded, isHubLinked: true), Is.Empty);
        });
    }

    /// <summary>
    /// Enforces structural Season/Arena rules and unlinked 1-season vs. Hub-linked 4-season validation in EN and VI.
    /// </summary>
    [TestCase(true, false, false, false, true, true, null)]
    [TestCase(false, true, false, false, false, true, null)]
    [TestCase(false, false, false, true, false, true, null)]
    [TestCase(true, true, false, false, false, false, "HNMO Hub")]
    [TestCase(true, true, false, false, true, true, null)]
    [TestCase(true, true, true, true, true, true, null)]
    [TestCase(true, false, true, false, true, true, null)]
    [TestCase(false, true, true, false, true, true, null)]
    [TestCase(false, false, true, true, true, true, null)]
    [TestCase(true, false, true, false, false, false, "HNMO Hub")]
    [TestCase(false, true, true, false, false, false, "HNMO Hub")]
    [TestCase(false, false, true, true, false, false, "HNMO Hub")]
    [TestCase(false, false, false, false, true, false, "Enable at least one playable season")]
    [TestCase(false, false, true, false, true, false, "Arena needs one other season on: Season 6.3, Season 9 or Classic.")]
    public void SeasonAndArenaCombinationsAreEnforcedInEnglishAndVietnamese(
        bool s6,
        bool s9,
        bool arena,
        bool classic,
        bool isHubLinked,
        bool expectedValid,
        string? expectedEnglishFragment)
    {
        var prevCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var settings = new HostSettings
            {
                SeasonSixEnabled = s6,
                SeasonNineEnabled = s9,
                ArenaEnabled = arena,
                ClassicEnabled = classic,
            };

            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
            var enErrors = HostSettingsValidator.Validate(settings, isHubLinked: isHubLinked);
            if (expectedValid)
            {
                Assert.That(enErrors, Is.Empty);
            }
            else
            {
                Assert.That(enErrors, Has.Some.Contains(expectedEnglishFragment!));
            }

            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("vi");
            var viErrors = HostSettingsValidator.Validate(settings, isHubLinked: isHubLinked);
            Assert.That(viErrors.Count, Is.EqualTo(enErrors.Count));
            if (!expectedValid)
            {
                if (expectedEnglishFragment == "Arena needs one other season on: Season 6.3, Season 9 or Classic.")
                {
                    Assert.That(viErrors, Has.Some.Contains("Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."));
                }
                else
                {
                    Assert.That(viErrors.Any(e => e.Contains("Arena", StringComparison.Ordinal) || e.Contains("season", StringComparison.OrdinalIgnoreCase)), Is.True);
                }
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    /// <summary>
    /// Verifies default values and lease-duration validation bounds for UPnP host settings.
    /// </summary>
    [Test]
    public void UpnpDefaultsAndLeaseBoundsAreValidated()
    {
        var defaults = new HostSettings();
        Assert.That(defaults.UpnpEnabled, Is.False);
        Assert.That(defaults.UpnpIncludeWebPort, Is.False, "the web game only when the host asks for it");
        Assert.That(defaults.UpnpIncludeGamePorts, Is.True);
        Assert.That(defaults.UpnpLeaseDurationSeconds, Is.EqualTo(3600));
        Assert.That(HostSettingsValidator.Validate(defaults), Is.Empty);

        var tooShort = new HostSettings { UpnpLeaseDurationSeconds = 299 };
        Assert.That(HostSettingsValidator.Validate(tooShort), Has.Some.Contains("UpnpLeaseDurationSeconds"));

        var tooLong = new HostSettings { UpnpLeaseDurationSeconds = 86401 };
        Assert.That(HostSettingsValidator.Validate(tooLong), Has.Some.Contains("UpnpLeaseDurationSeconds"));
    }

    /// <summary>
    /// Verifies that <see cref="HostSettingsValidator"/> validates <c>ManagementAllowedPeers</c> and
    /// <c>TrustedControlProxies</c> using private CIDR/IP rules and provides Vietnamese labels including <c>ManagementControlPort</c>.
    /// </summary>
    [Test]
    public void ValidatorValidatesManagementPeersAndProxiesWithVietnameseLabels()
    {
        var prevCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var valid = new HostSettings
            {
                ManagementControlPort = 9090,
                ManagementAllowedPeers = ["100.64.0.10/32", "192.168.10.0/24", "fd00::1"],
                TrustedControlProxies = ["100.64.0.55/32", "10.0.0.1"],
            };
            Assert.That(HostSettingsValidator.Validate(valid), Is.Empty);

            var invalid = new HostSettings
            {
                ManagementControlPort = 70000,
                ManagementAllowedPeers = ["0.0.0.0/0"],
                TrustedControlProxies = ["203.0.113.0/24"],
            };
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
            var enErrors = HostSettingsValidator.Validate(invalid);
            Assert.That(enErrors, Has.Some.Contains(nameof(HostSettings.ManagementControlPort)));
            Assert.That(enErrors, Has.Some.Contains(nameof(HostSettings.ManagementAllowedPeers)));
            Assert.That(enErrors, Has.Some.Contains(nameof(HostSettings.TrustedControlProxies)));

            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("vi");
            var viErrors = HostSettingsValidator.Validate(invalid);
            Assert.That(viErrors, Has.Some.Contains("Cổng điều khiển quản lý (ManagementControlPort)"));
            Assert.That(viErrors, Has.Some.Contains("Thiết bị quản lý được phép (ManagementAllowedPeers)"));
            Assert.That(viErrors, Has.Some.Contains("Proxy riêng đáng tin cậy (TrustedControlProxies)"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    /// <summary>The management port can't be one that a season uses, on or off, separate or with the Shared Host.</summary>
    /// <param name="port">A port of a season with the default base ports.</param>
    [TestCase(44405)]
    [TestCase(8096)]
    [TestCase(8099)]
    [TestCase(44506)]
    [TestCase(44706)]
    [TestCase(45901)]
    [TestCase(46106)]
    [TestCase(46280)]
    public void ValidatorRefusesAManagementPortOfASeason(int port)
    {
        Assert.That(HostSettingsValidator.Validate(new HostSettings { ManagementControlPort = port }), Has.Some.Contains(nameof(HostSettings.ManagementControlPort)));
    }

    /// <summary>A settings file that can't be read is left as it is instead of being replaced by the defaults.</summary>
    [Test]
    public void LoadOrMigrateKeepsAnUnreadableFile()
    {
        var path = Path.Combine(this._tempDir, "unreadable.json");
        File.WriteAllText(path, "{ broken");
        Assert.That(() => HostSettingsStore.LoadOrMigrate(path, null, null), Throws.TypeOf<HostSettingsUnreadableException>());
        Assert.That(File.ReadAllText(path), Is.EqualTo("{ broken"));
    }

    /// <summary>A settings file holding only ports reports <c>LauncherEnabled</c> as absent so the caller keeps the program default.</summary>
    [Test]
    public void FileHasPropertyDetectsMissingAndExplicitLauncherEnabled()
    {
        var portsOnly = Path.Combine(this._tempDir, "ports-only.json");
        File.WriteAllText(portsOnly, """
            {
              "WebPort": 18480,
              "AdminPort": 18495,
              "ConnectServerPort": 45606,
              "DatabasePort": 15844
            }
            """);

        var explicitFalse = Path.Combine(this._tempDir, "explicit-false.json");
        File.WriteAllText(explicitFalse, """
            {
              "WebPort": 18480,
              "LauncherEnabled": false
            }
            """);

        Assert.Multiple(() =>
        {
            Assert.That(HostSettingsStore.FileHasProperty(portsOnly, nameof(HostSettings.LauncherEnabled)), Is.False);
            Assert.That(HostSettingsStore.FileHasProperty(portsOnly, "WebPort"), Is.True);
            Assert.That(HostSettingsStore.FileHasProperty(portsOnly, "webport"), Is.True);
            Assert.That(HostSettingsStore.FileHasProperty(explicitFalse, nameof(HostSettings.LauncherEnabled)), Is.True);
            Assert.That(HostSettingsStore.FileHasProperty(Path.Combine(this._tempDir, "missing.json"), nameof(HostSettings.LauncherEnabled)), Is.False);
        });
    }
}
