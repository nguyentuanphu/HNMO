// <copyright file="SeasonPanelsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;

/// <summary>The admin home page's big season buttons (<see cref="SeasonPanels"/>).</summary>
[TestFixture]
public class SeasonPanelsTests
{
    /// <summary>Season 6.3's panel: Season 9's is the next port when it's on, and off otherwise.</summary>
    [Test]
    public void SeasonSixPanelPointsToSeasonNineOnTheNextPort()
    {
        var settings = new HostSettings { AdminPort = 8095, SeasonNineEnabled = true };
        var panels = SeasonPanels.For("s6", settings, "http", "localhost");
        Assert.Multiple(() =>
        {
            Assert.That(panels[0], Is.EqualTo(new SeasonPanel("s6", "http://localhost:8095/", true)));
            Assert.That(panels[1], Is.EqualTo(new SeasonPanel("s9", "http://localhost:8096/", false)));
            Assert.That(SeasonPanels.SharedSettingsUrl(panels), Is.EqualTo("accounts"));
        });

        settings.SeasonNineEnabled = false;
        Assert.That(SeasonPanels.For("s6", settings, "http", "localhost")[1].Url, Is.Null, "Season 9 is off");
    }

    /// <summary>Season 9's panel points back to Season 6.3's, where the shared settings are.</summary>
    [Test]
    public void SeasonNinePanelPointsBackToSeasonSix()
    {
        var panels = SeasonPanels.For("s9", new HostSettings { AdminPort = 9000 }, "https", "host.tail");
        Assert.Multiple(() =>
        {
            Assert.That(panels[0], Is.EqualTo(new SeasonPanel("s6", "https://host.tail:9000/", false)));
            Assert.That(panels[1], Is.EqualTo(new SeasonPanel("s9", "https://host.tail:9001/", true)));
            Assert.That(SeasonPanels.SharedSettingsUrl(panels), Is.EqualTo("https://host.tail:9000/accounts"));
        });
    }

    /// <summary>The Arena's panel is two ports up, shown when the Arena is on or when it's this panel.</summary>
    [Test]
    public void TheArenaPanelIsTwoPortsUp()
    {
        Assert.That(SeasonPanels.For("s6", new HostSettings { AdminPort = 8095 }, "http", "localhost")[2].Url, Is.Null, "the Arena is off");
        var on = SeasonPanels.For("s6", new HostSettings { AdminPort = 8095, ArenaEnabled = true }, "http", "localhost");
        Assert.That(on[2], Is.EqualTo(new SeasonPanel("arena", "http://localhost:8097/", false)));
        var inArena = SeasonPanels.For("arena", new HostSettings { AdminPort = 8095 }, "http", "localhost");
        Assert.Multiple(() =>
        {
            Assert.That(inArena[2], Is.EqualTo(new SeasonPanel("arena", "http://localhost:8097/", true)));
            Assert.That(SeasonPanels.SharedSettingsUrl(inArena), Is.EqualTo("http://localhost:8095/accounts"));
        });
    }

    /// <summary>Classic 0.97d's panel is three ports up, shown when Classic is on or when it's this panel.</summary>
    [Test]
    public void TheClassicPanelIsThreePortsUp()
    {
        Assert.That(SeasonPanels.For("s6", new HostSettings { AdminPort = 8095 }, "http", "localhost")[3].Url, Is.Null, "Classic is off");
        var on = SeasonPanels.For("s6", new HostSettings { AdminPort = 8095, ClassicEnabled = true }, "http", "localhost");
        Assert.That(on[3], Is.EqualTo(new SeasonPanel("classic", "http://localhost:8098/", false)));
        var inClassic = SeasonPanels.For("classic", new HostSettings { AdminPort = 8095 }, "http", "localhost");
        Assert.Multiple(() =>
        {
            Assert.That(inClassic[3], Is.EqualTo(new SeasonPanel("classic", "http://localhost:8098/", true)));
            Assert.That(SeasonPanels.SharedSettingsUrl(inClassic), Is.EqualTo("http://localhost:8095/accounts"));
        });
    }

    /// <summary>
    /// Through the website's admin path (owner, 2026-11-21) every panel is under one path: Season 6.3's at the path,
    /// Season 9's under "s9/", the Arena's under "arena/", and Classic 0.97d's under "classic/", seen from whichever panel.
    /// </summary>
    [Test]
    public void ThroughTheWebsiteThePanelsShareOnePath()
    {
        var settings = new HostSettings { SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true };
        foreach (var (current, baseUri) in new[]
        {
            ("s6", "https://site.vn/admin-x/"),
            ("s9", "https://site.vn/admin-x/s9/"),
            ("arena", "https://site.vn/admin-x/arena/"),
            ("classic", "https://site.vn/admin-x/classic/"),
        })
        {
            var panels = SeasonPanels.ForWebsite(current, settings, baseUri);
            Assert.That(
                panels.Select(p => p.Url),
                Is.EqualTo(new[]
                {
                    "https://site.vn/admin-x/",
                    "https://site.vn/admin-x/s9/",
                    "https://site.vn/admin-x/arena/",
                    "https://site.vn/admin-x/classic/",
                }),
                current);
            Assert.That(panels.Single(p => p.IsCurrent).Season, Is.EqualTo(current));
        }

        var offPanels = SeasonPanels.ForWebsite("s6", new HostSettings(), "https://site.vn/admin-x/");
        Assert.That(offPanels[2].Url, Is.Null, "the Arena is off");
        Assert.That(offPanels[3].Url, Is.Null, "Classic is off");
    }

    /// <summary>Classic 0.97d appears on port +3 and under classic/ whenever enabled or currently running.</summary>
    [Test]
    public void ClassicPanelAppearsWhenEnabledOrCurrent()
    {
        var enabled = SeasonPanels.For("s6", new HostSettings { AdminPort = 8095, ClassicEnabled = true }, "http", "localhost");
        Assert.That(enabled, Has.Count.EqualTo(4));
        Assert.That(enabled[3], Is.EqualTo(new SeasonPanel("classic", "http://localhost:8098/", false)));

        var website = SeasonPanels.ForWebsite("classic", new HostSettings { ClassicEnabled = true }, "https://site.vn/admin-x/classic/");
        Assert.That(website, Has.Count.EqualTo(4));
        Assert.That(website[3], Is.EqualTo(new SeasonPanel("classic", "https://site.vn/admin-x/classic/", true)));

        if (HnmoSeasonInstance.SupportsClassicStandalone)
        {
            Assert.That(HnmoSeasonInstance.Parse("CLASSIC"), Is.EqualTo(HnmoSeasonInstance.Classic));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.Parse("CLASSIC"));
        }

        Assert.That(HnmoSeasonInstance.DatabaseNameFor("classic", "hnmo"), Is.EqualTo("hnmo_classic"));
        Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_classic"), Is.EqualTo("hnmo"));
        Assert.That(HnmoSeasonInstance.PortOffsetFor("classic"), Is.EqualTo(300));
    }

    /// <summary>When Season 6.3 is disabled and Season 9 runs solo, Season 6.3's panel URL is null and SharedSettingsUrl points to the active panel.</summary>
    [Test]
    public void SeasonNineSoloHidesSeasonSixUrlAndKeepsSharedSettingsWorking()
    {
        var settings = new HostSettings { AdminPort = 8095, SeasonSixEnabled = false, SeasonNineEnabled = true };
        var panels = SeasonPanels.For("s9", settings, "http", "localhost");
        Assert.Multiple(() =>
        {
            Assert.That(panels[0], Is.EqualTo(new SeasonPanel("s6", null, false)));
            Assert.That(panels[1], Is.EqualTo(new SeasonPanel("s9", "http://localhost:8096/", true)));
            Assert.That(SeasonPanels.SharedSettingsUrl(panels), Is.EqualTo("accounts"));
        });

        var webPanels = SeasonPanels.ForWebsite("s9", settings, "https://site.vn/admin-x/s9/");
        Assert.That(webPanels[0].Url, Is.Null);
        Assert.That(webPanels[1].Url, Is.EqualTo("https://site.vn/admin-x/s9/"));
    }

    /// <summary>When Classic runs solo (Season 6.3 and Season 9 off), both S6 and S9 URLs are null and SharedSettingsUrl points to the active Classic panel.</summary>
    [Test]
    public void ClassicSoloHidesS6S9UrlsAndRoutesSharedSettingsToClassic()
    {
        var settings = new HostSettings
        {
            AdminPort = 8095,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
        };
        var panels = SeasonPanels.For("classic", settings, "http", "localhost");
        Assert.Multiple(() =>
        {
            Assert.That(panels[0], Is.EqualTo(new SeasonPanel("s6", null, false)));
            Assert.That(panels[1], Is.EqualTo(new SeasonPanel("s9", null, false)));
            Assert.That(panels[2], Is.EqualTo(new SeasonPanel("arena", null, false)));
            Assert.That(panels[3], Is.EqualTo(new SeasonPanel("classic", "http://localhost:8098/", true)));
            Assert.That(SeasonPanels.SharedSettingsUrl(panels), Is.EqualTo("accounts"));
        });

        var fromOther = SeasonPanels.For("s6", settings, "http", "localhost");
        Assert.That(SeasonPanels.SharedSettingsUrl(fromOther), Is.EqualTo("http://localhost:8098/accounts"));

        var webPanels = SeasonPanels.ForWebsite("classic", settings, "https://site.vn/admin-x/classic/");
        Assert.That(webPanels[0].Url, Is.Null);
        Assert.That(webPanels[1].Url, Is.Null);
        Assert.That(webPanels[3].Url, Is.EqualTo("https://site.vn/admin-x/classic/"));
    }
}
