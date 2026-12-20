// <copyright file="I301Al4LauncherSplitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Text.Json;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Full-split launcher and port/environment matrix tests for i301 Slice AL-4:
/// pinned <c>Shared</c> host resolution, split <c>s6</c> (<c>AdminPort + 0</c>, <c>GameServer + 0</c>,
/// <c>hnmo_s6</c>), and <c>s9</c>/<c>arena</c>/<c>classic</c> port/environment/database resolution.
/// </summary>
[TestFixture]
public class I301Al4LauncherSplitTests
{
    /// <summary>
    /// Verifies full-split <c>Shared</c> mode pins AdminPanel and ConnectServer to base ports across every
    /// enabled realm combination without floating promotion.
    /// </summary>
    /// <param name="s6">Whether Season 6.3 is enabled.</param>
    /// <param name="s9">Whether Season 9 is enabled.</param>
    /// <param name="arena">Whether Arena is enabled.</param>
    /// <param name="classic">Whether Classic is enabled.</param>
    [TestCase(true, false, false, false)]
    [TestCase(false, true, false, false)]
    [TestCase(false, false, false, true)]
    [TestCase(true, true, true, true)]
    [TestCase(false, false, false, false)]
    public void SharedHostMode_PinsAdminAndConnectPortsAcrossAllRealmCombinations(bool s6, bool s9, bool arena, bool classic)
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
        };

        var live = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, live), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, live), Is.EqualTo(44406));
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(null, options), Is.EqualTo(8095));
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(null, options, live), Is.EqualTo(44406));

            Assert.That(live.GetPrimaryAdminPort(), Is.EqualTo(8095));
            Assert.That(live.GetPrimaryConnectServerPort(), Is.EqualTo(44406));
            Assert.That(live.GetAdminPanelHostSeason(), Is.EqualTo("shared"));
            Assert.That(live.GetConnectServerHostMode(), Is.EqualTo(HnmoHostMode.Shared));
        });
    }

    /// <summary>
    /// Verifies split <c>s6</c> (<c>AdminPort + 0</c>, <c>GameServer + 0</c>) and <c>s9</c>/<c>arena</c>/<c>classic</c>
    /// secondary port offsets on <see cref="LauncherOptions"/> and <see cref="HnmoSeasonInstance"/>.
    /// </summary>
    [Test]
    public void SplitRealms_ResolveExpectedAdminAndConnectOffsets()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:18095",
            ConnectServerPort = 45406,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.SeasonSix), Is.EqualTo(0));
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:18095"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(45406));

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonNine), Is.EqualTo(1));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.SeasonNine), Is.EqualTo(100));
            Assert.That(options.SeasonNineAdminUrl, Is.EqualTo("http://127.0.0.1:18096"));
            Assert.That(options.SeasonNineConnectServerPort, Is.EqualTo(45506));

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Arena), Is.EqualTo(2));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Arena), Is.EqualTo(200));
            Assert.That(options.ArenaAdminUrl, Is.EqualTo("http://127.0.0.1:18097"));
            Assert.That(options.ArenaConnectServerPort, Is.EqualTo(45606));

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(3));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(300));
            Assert.That(options.ClassicAdminUrl, Is.EqualTo("http://127.0.0.1:18098"));
            Assert.That(options.ClassicConnectServerPort, Is.EqualTo(45706));
        });
    }

    /// <summary>
    /// Verifies <see cref="GameLauncher.BuildSharedHostEnvironment"/> and <see cref="GameLauncher.BuildRealmProcessEnvironment"/>
    /// emit the full-split environment variables across <c>shared</c>, <c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c>.
    /// </summary>
    /// <param name="season">Target season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void EnvironmentBuilders_EmitExpectedSharedAndRealmSplitVariables(string season)
    {
        var sharedEnv = GameLauncher.BuildSharedHostEnvironment("al4-secret", " hnmo_shared ");
        var sharedWithoutCustomDb = GameLauncher.BuildSharedHostEnvironment("al4-secret", "   ");
        var realmEnvSplit = GameLauncher.BuildRealmProcessEnvironment(season, "http://127.0.0.1:8095///", "al4-secret", splitSeasonSixDatabase: true);
        var realmEnvNoSplit = GameLauncher.BuildRealmProcessEnvironment(season, "http://127.0.0.1:8095", "al4-secret", splitSeasonSixDatabase: false);

        Assert.Multiple(() =>
        {
            Assert.That(sharedEnv["HNMO_HOST_MODE"], Is.EqualTo("shared"));
            Assert.That(sharedEnv["HNMO_SEASON"], Is.EqualTo("s6"));
            Assert.That(sharedEnv["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("al4-secret"));
            Assert.That(sharedEnv["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo_shared"));
            Assert.That(sharedWithoutCustomDb.ContainsKey("HNMO_SHARED_DB_NAME"), Is.False);

            Assert.That(realmEnvSplit["HNMO_HOST_MODE"], Is.EqualTo("realm"));
            Assert.That(realmEnvSplit["HNMO_SEASON"], Is.EqualTo(season));
            Assert.That(realmEnvSplit["HNMO_SHARED_HOST_URL"], Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(realmEnvSplit["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("al4-secret"));
            Assert.That(realmEnvSplit[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar], Is.EqualTo("1"));
            Assert.That(realmEnvNoSplit.ContainsKey(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar), Is.False);
        });
    }

    /// <summary>
    /// Verifies <see cref="HnmoSeasonInstance.RequiredDatabasesFor(HostSettings, bool?)"/> and
    /// <see cref="ControlEndpoints.BuildSeasonsPayload"/> in full-split <c>StandaloneSharedHostMode</c>.
    /// </summary>
    [Test]
    public void RequiredDatabasesAndSeasonsPayload_ReflectFullSplitFourRealmsAndArenaGating()
    {
        var allFour = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            ConnectServerPort = 44406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var s9Only = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true, // Must be gated off without s6
            ClassicEnabled = false,
        };

        Assert.Multiple(() =>
        {
            Assert.That(
                HnmoSeasonInstance.RequiredDatabasesFor(allFour),
                Is.EqualTo(new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));
            Assert.That(
                HnmoSeasonInstance.RequiredDatabasesFor(s9Only),
                Is.EqualTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena" }));
        });

        var options = new LauncherOptions
        {
            StandaloneSharedHostMode = true,
            ConnectServerPort = 44406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        using var allDoc = JsonDocument.Parse(JsonSerializer.Serialize(
            ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: null, seasonNineDataAvailable: true)));
        var connect = allDoc.RootElement.GetProperty("connect");
        Assert.Multiple(() =>
        {
            Assert.That(allDoc.RootElement.GetProperty("s6").GetBoolean(), Is.True);
            Assert.That(allDoc.RootElement.GetProperty("s9").GetBoolean(), Is.True);
            Assert.That(allDoc.RootElement.GetProperty("classic").GetBoolean(), Is.True);
            Assert.That(connect.GetProperty("s6").GetInt32(), Is.EqualTo(44406));
            Assert.That(connect.GetProperty("s9").GetInt32(), Is.EqualTo(44506));
            Assert.That(connect.GetProperty("arena").GetInt32(), Is.EqualTo(44606));
            Assert.That(connect.GetProperty("classic").GetInt32(), Is.EqualTo(44706));
        });

        // Disabling S6 gates Arena off in /data/seasons.json while keeping S9 and Classic on their split offsets.
        var noS6Options = new LauncherOptions
        {
            StandaloneSharedHostMode = true,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        using var noS6Doc = JsonDocument.Parse(JsonSerializer.Serialize(
            ControlEndpoints.BuildSeasonsPayload(noS6Options, launcher: null, readiness: null, seasonNineDataAvailable: true)));
        var noS6Connect = noS6Doc.RootElement.GetProperty("connect");
        Assert.Multiple(() =>
        {
            Assert.That(noS6Connect.GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(noS6Connect.GetProperty("s9").GetInt32(), Is.EqualTo(44506));
            Assert.That(noS6Connect.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(noS6Connect.GetProperty("classic").GetInt32(), Is.EqualTo(44706));
        });
    }
}
