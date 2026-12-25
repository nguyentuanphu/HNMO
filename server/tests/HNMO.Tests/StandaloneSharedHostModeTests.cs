// <copyright file="StandaloneSharedHostModeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// Focused tests for 1.0.9 i301 Slice 5: pinned standalone Shared Host settings and symmetric realm DB resolution.
/// </summary>
[TestFixture]
public class StandaloneSharedHostModeTests
{
    /// <summary>Verifies S9-only in standalone Shared Host mode requires <c>hnmo</c> and <c>hnmo_s9</c>, never <c>hnmo_s6</c>.</summary>
    [Test]
    public void SeasonNineOnlyInStandaloneSharedHostModeOmitsSeasonSixDatabaseAndPinsPorts()
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ClassicEnabled = false,
            ArenaEnabled = false,
        };

        var dbs = HnmoSeasonInstance.RequiredDatabasesFor(settings);
        Assert.Multiple(() =>
        {
            Assert.That(dbs, Is.EqualTo(new[] { "hnmo", "hnmo_s9" }));
            Assert.That(dbs, Does.Not.Contain("hnmo_s6"));
            Assert.That(settings.GetPrimaryAdminPort(), Is.EqualTo(8095));
            Assert.That(settings.GetPrimaryConnectServerPort(), Is.EqualTo(44406));
            Assert.That(settings.GetAdminPanelHostSeason(), Is.EqualTo("shared"));
            Assert.That(settings.GetConnectServerHostMode(), Is.EqualTo(HnmoHostMode.Shared));
        });
    }

    /// <summary>Verifies Classic-only in standalone Shared Host mode requires <c>hnmo</c> and <c>hnmo_classic</c>, never promotes Classic to host owner.</summary>
    [Test]
    public void ClassicOnlyInStandaloneSharedHostModeOmitsSeasonSixDatabaseAndNeverPromotesClassic()
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
            ArenaEnabled = false,
        };

        var dbs = HnmoSeasonInstance.RequiredDatabasesFor(settings);
        Assert.Multiple(() =>
        {
            Assert.That(dbs, Is.EqualTo(new[] { "hnmo", "hnmo_classic" }));
            Assert.That(dbs, Does.Not.Contain("hnmo_s6"));
            Assert.That(settings.GetPrimaryAdminPort(), Is.EqualTo(8095));
            Assert.That(settings.GetPrimaryConnectServerPort(), Is.EqualTo(44406));
            Assert.That(settings.GetAdminPanelHostSeason(), Is.EqualTo("shared"));
        });
    }

    /// <summary>Verifies legacy AllInOne mode preserves floating primary port promotion and JSON round-trip defaults.</summary>
    [Test]
    public void LegacyAllInOneModePreservesFloatingPrimaryBehavior()
    {
        var json = JsonSerializer.Deserialize<HostSettings>("{\"SeasonSixEnabled\":false,\"ClassicEnabled\":true,\"AdminPort\":8095,\"ConnectServerPort\":44406}")!;
        Assert.Multiple(() =>
        {
            Assert.That(json.StandaloneSharedHostMode, Is.False);
            Assert.That(json.SharedHostDatabaseName, Is.EqualTo("hnmo"));
            Assert.That(json.GetPrimaryAdminPort(), Is.EqualTo(8098));
            Assert.That(json.GetPrimaryConnectServerPort(), Is.EqualTo(44706));
            Assert.That(json.GetAdminPanelHostSeason(), Is.EqualTo(HnmoSeasonInstance.Classic));
            Assert.That(json.GetConnectServerHostMode(), Is.EqualTo(HnmoHostMode.AllInOne));
            Assert.That(HnmoSeasonInstance.ResolveRealmDatabaseName("s6", "hnmo", standaloneSharedHost: false), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.ResolveRealmDatabaseName("s6", "hnmo", standaloneSharedHost: true), Is.EqualTo("hnmo_s6"));
        });
    }

    /// <summary>Verifies <see cref="HnmoSeasonInstance.IsStandaloneSharedHostEnabled"/> checks settings and env value.</summary>
    [Test]
    public void IsStandaloneSharedHostEnabledDetectsSettingsOrEnv()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(new HostSettings { StandaloneSharedHostMode = false }, "allinone"), Is.False);
            Assert.That(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(new HostSettings { StandaloneSharedHostMode = true }, "allinone"), Is.True);
            Assert.That(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(new HostSettings { StandaloneSharedHostMode = false }, "shared"), Is.True);
            Assert.That(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(new HostSettings { StandaloneSharedHostMode = false }, " SHARED "), Is.True);
            Assert.That(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(new HostSettings { StandaloneSharedHostMode = false }, "realm"), Is.False);
        });
    }
}
