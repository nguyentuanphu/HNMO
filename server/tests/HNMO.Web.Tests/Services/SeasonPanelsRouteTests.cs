// <copyright file="SeasonPanelsRouteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Services;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>Tests for <see cref="SeasonPanels.PanelUrlForRoute"/> route preservation when switching seasons.</summary>
[TestFixture]
public sealed class SeasonPanelsRouteTests
{
    [Test]
    public void PanelUrlForRoute_PreservesListRouteAndStripsQueryAcrossSeasons()
    {
        var panel = new SeasonPanel(HnmoSeasonInstance.SeasonNine, "http://127.0.0.1:8096/", false);
        Assert.That(SeasonPanels.PanelUrlForRoute(panel, "bots"), Is.EqualTo("http://127.0.0.1:8096/bots"));
        Assert.That(SeasonPanels.PanelUrlForRoute(panel, "/s6-events?tab=1"), Is.EqualTo("http://127.0.0.1:8096/s6-events"));
    }

    [Test]
    public void PanelUrlForRoute_MapsIdRoutesToListOrStartPage()
    {
        var seasonPanel = new SeasonPanel(HnmoSeasonInstance.SeasonNine, "http://127.0.0.1:8096/", false);
        var sharedPanel = new SeasonPanel(SeasonPanels.SharedHost, "http://127.0.0.1:8095/", false);

        Assert.That(SeasonPanels.PanelUrlForRoute(seasonPanel, "guild/11111111-1111-1111-1111-111111111111"), Is.EqualTo("http://127.0.0.1:8096/guilds"));
        Assert.That(SeasonPanels.PanelUrlForRoute(seasonPanel, "gameServer/1/map/11111111-1111-1111-1111-111111111111"), Is.EqualTo("http://127.0.0.1:8096/"));
        Assert.That(SeasonPanels.PanelUrlForRoute(sharedPanel, "accounts/alice/season"), Is.EqualTo("http://127.0.0.1:8095/accounts"));
        Assert.That(SeasonPanels.PanelUrlForRoute(seasonPanel, "accounts/alice/season"), Is.EqualTo("http://127.0.0.1:8096/"));
    }

    [Test]
    public void PanelUrlForRoute_FallsBackToRootForSharedHostOnlyRoutesOnSeasonPanel()
    {
        var seasonPanel = new SeasonPanel(HnmoSeasonInstance.SeasonNine, "http://127.0.0.1:8096/", false);
        var sharedPanel = new SeasonPanel(SeasonPanels.SharedHost, "http://127.0.0.1:8095/", false);

        Assert.That(SeasonPanels.PanelUrlForRoute(seasonPanel, "host-profile"), Is.EqualTo("http://127.0.0.1:8096/"));
        Assert.That(SeasonPanels.PanelUrlForRoute(sharedPanel, "host-profile"), Is.EqualTo("http://127.0.0.1:8095/host-profile"));
    }
}
