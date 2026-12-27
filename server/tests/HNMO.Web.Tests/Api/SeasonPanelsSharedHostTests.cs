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
            Assert.That(SeasonPanels.RealmAdminUrl("s6", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8099/"));
            Assert.That(SeasonPanels.RealmAdminUrl("s9", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8096/"));
            Assert.That(SeasonPanels.RealmAdminUrl("arena", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8097/"));
            Assert.That(SeasonPanels.RealmAdminUrl("classic", classicOnly, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8098/"));
        });
    }

    /// <summary>Verifies <see cref="SeasonPanels.IsSharedHostSettingsRoute"/> distinguishes shared vs per-realm routes.</summary>
    /// <param name="route">AdminPanel route.</param>
    /// <param name="expected">Expected classification.</param>
    [TestCase("/accounts", true)]
    [TestCase("/host-profile", true)]
    [TestCase("website?tab=theme", true)]
    [TestCase("/website-appearance", true)]
    [TestCase("/news", true)]
    [TestCase("/bank-topups", true)]
    [TestCase("/topup-milestones", true)]
    [TestCase("/vip/plans", true)]
    [TestCase("/activity-log", true)]
    [TestCase("/community", true)]
    [TestCase("/account-safety", true)]
    [TestCase("/host-settings", true)]
    [TestCase("/gift-codes", true)]
    [TestCase("/event-alerts", true)]
    [TestCase("/bank-top-up", false)]
    [TestCase("/top-up-milestones", false)]
    [TestCase("/live-view", false)]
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

    /// <summary>Verifies <see cref="SeasonPanels.For"/>, <see cref="SeasonPanels.ForWebsite"/>, and <see cref="SeasonPanels.SharedSettingsUrl"/> expose the pinned Shared Host panel.</summary>
    [Test]
    public void StandaloneSharedHostIncludesSharedPanelAndWebsitePrefix()
    {
        var settings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            ClassicEnabled = true,
        };

        var direct = SeasonPanels.For("classic", settings, "http", "127.0.0.1");
        var web = SeasonPanels.ForWebsite("classic", settings, "https://example.test/admin/classic/");
        var webFromS6 = SeasonPanels.ForWebsite("s6", settings, "https://example.test/admin/s6/");
        var directFromSplitS6 = SeasonPanels.ForRequest("s6", settings, "http://192.168.1.10:8099/", "http://192.168.1.10:8099/");
        var legacy = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(direct[0].Season, Is.EqualTo("shared"));
            Assert.That(direct[0].Url, Is.EqualTo("http://127.0.0.1:8095/"));
            Assert.That(direct.First(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("http://127.0.0.1:8099/"));
            Assert.That(SeasonPanels.SharedSettingsUrl(direct), Is.EqualTo("http://127.0.0.1:8095/accounts"));

            Assert.That(web[0].Season, Is.EqualTo("shared"));
            Assert.That(web[0].Url, Is.EqualTo("https://example.test/admin/"));
            Assert.That(web.First(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("https://example.test/admin/s6/"));
            Assert.That(SeasonPanels.SharedSettingsUrl(web), Is.EqualTo("https://example.test/admin/accounts"));

            Assert.That(webFromS6[0].Url, Is.EqualTo("https://example.test/admin/"));
            Assert.That(webFromS6.First(p => p.Season == HnmoSeasonInstance.SeasonSix), Is.EqualTo(new SeasonPanel("s6", "https://example.test/admin/s6/", true)));
            Assert.That(webFromS6.First(p => p.Season == HnmoSeasonInstance.Classic).Url, Is.EqualTo("https://example.test/admin/classic/"));

            Assert.That(directFromSplitS6[0].Url, Is.EqualTo("http://192.168.1.10:8095/"));
            Assert.That(directFromSplitS6.First(p => p.Season == HnmoSeasonInstance.SeasonSix).Url, Is.EqualTo("http://192.168.1.10:8099/"));

            Assert.That(SeasonPanels.RealmAdminUrl("s6", legacy, "http", "127.0.0.1"), Is.EqualTo("http://127.0.0.1:8095/"));
            Assert.That(SeasonPanels.ForWebsite("s6", legacy, "https://example.test/s6/")[0].Url, Is.EqualTo("https://example.test/s6/"));

            var allOff = new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                SeasonSixEnabled = true,
                ClassicEnabled = false,
            };
            var directAllOff = SeasonPanels.For("shared", allOff, "http", "127.0.0.1");
            var webAllOff = SeasonPanels.ForWebsite("shared", allOff, "https://example.test/admin/");
            Assert.That(directAllOff.Single(p => p.Season == HnmoSeasonInstance.Classic).Url, Is.Null);
            Assert.That(webAllOff.Single(p => p.Season == HnmoSeasonInstance.Classic).Url, Is.Null);
        });
    }
}
