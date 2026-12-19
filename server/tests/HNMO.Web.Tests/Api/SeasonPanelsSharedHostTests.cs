// <copyright file="SeasonPanelsSharedHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Tests verifying <see cref="SeasonPanels"/> routes shared settings to the pinned Shared Host
/// while keeping per-realm editing explicit in standalone Shared Host mode.
/// </summary>
[TestFixture]
public class SeasonPanelsSharedHostTests
{
    /// <summary>Verifies pinned Shared Host always owns host/website settings even for Classic-only or S9-only configs.</summary>
    [Test]
    public void StandaloneSharedHostRoutesSharedSettingsToPinnedHost()
    {
        var classicOnly = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(SeasonPanels.SharedHostUrl(classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8095/"));
            Assert.That(SeasonPanels.SharedHostSettingsUrl("classic", classicOnly, "http", "127.0.0.1", "website"), Is.EqualTo("http://127.0.0.1:8095/website"));
            Assert.That(SeasonPanels.SharedHostSettingsUrl("shared", classicOnly, "http", "127.0.0.1", "accounts"), Is.EqualTo("accounts"));
            Assert.That(SeasonPanels.RealmAdminUrl("s6", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8095/"));
            Assert.That(SeasonPanels.RealmAdminUrl("s9", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8096/"));
            Assert.That(SeasonPanels.RealmAdminUrl("arena", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8097/"));
            Assert.That(SeasonPanels.RealmAdminUrl("classic", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8098/"));
        });
    }

    /// <summary>Verifies <see cref="SeasonPanels.IsSharedHostSettingsRoute"/> distinguishes shared vs per-realm routes.</summary>
    /// <param name="route">AdminPanel route.</param>
    /// <param name="expected">Expected classification.</param>
    [TestCase("/accounts", true)]
    [TestCase("website?tab=theme", true)]
    [TestCase("/vip/plans", true)]
    [TestCase("/host-settings", true)]
    [TestCase("/gift-codes", true)]
    [TestCase("/market", false)]
    [TestCase("/jewel-bank", false)]
    [TestCase("/escrow", false)]
    [TestCase("/monsters/edit", false)]
    public void IsSharedHostSettingsRouteClassifiesRoutes(string route, bool expected)
    {
        Assert.That(SeasonPanels.IsSharedHostSettingsRoute(route), Is.EqualTo(expected));
    }

    /// <summary>Verifies legacy AllInOne mode keeps existing <see cref="SeasonPanels.SharedHostSettingsUrl"/> fallback unchanged.</summary>
    [Test]
    public void LegacyAllInOneModeKeepsFloatingSharedSettingsUrl()
    {
        var s9Only = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 8095,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
        };

        Assert.That(SeasonPanels.SharedHostSettingsUrl("s9", s9Only, "http", "127.0.0.1", "accounts"), Is.EqualTo("accounts"));
    }
}
