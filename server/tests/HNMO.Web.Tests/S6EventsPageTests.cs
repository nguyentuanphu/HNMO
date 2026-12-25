// <copyright file="S6EventsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Admin page route and store persistence verification for <see cref="S6Events"/>.
/// </summary>
[TestFixture]
public class S6EventsPageTests
{
    /// <summary>The place where the last man standing fight starts is chosen on its map; only its two numbers change.</summary>
    [Test]
    public void TheFightPlaceIsChosenOnTheMap()
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, S6EventsPlugIn, S6EventsConfiguration>(file => new S6EventsConfiguration { FileName = file });
        page.AddMap(64, "Duel Arena", new byte[3 + (256 * 256)]);
        var cut = page.Render<S6Events>("#s6-lms-place");
        page.ChoosePlace(cut, "s6-lms-place", 100, 90);
        page.SaveAndCompare(cut, "button.btn-primary", c => (c.LmsArenaX, c.LmsArenaY) = (100, 90));
    }

    /// <summary>The host chooses the channel of the events; the page says when it's off and which events it cost.</summary>
    [Test]
    public void TheChannelIsChosenAndItsStateIsShown()
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, S6EventsPlugIn, S6EventsConfiguration>(file => new S6EventsConfiguration { FileName = file });
        S6EventsStore.Open(page.File).RecordMissedSlot("lms", "2026-12-25 20:30");
        page.Context.Services.AddSingleton<IList<IManageableServer>>([Channel(0, "Lorencia", ServerState.Started), Channel(1, "Noria", ServerState.Stopped)]);
        var cut = page.Render<S6Events>("#s6-channel");
        Assert.That(cut.FindAll("#s6-channel option").Select(o => o.TextContent), Is.EqualTo(new[] { "The first channel which is on", "Lorencia", "Noria" }));
        Assert.That(cut.FindAll("#s6-channel-off"), Is.Empty);
        Assert.That(cut.Find("#s6-channel-missed").TextContent, Does.Contain("Last Man Standing (2026-12-25 20:30)"));

        cut.Find("#s6-channel").Change("1");
        Assert.That(cut.Find("#s6-channel-off").TextContent, Does.Contain("off now"));
        page.SaveAndCompare(cut, "button.btn-primary", c => c.GameServerId = 1);

        static IManageableServer Channel(int id, string name, ServerState state)
        {
            var server = new Mock<IManageableServer>();
            server.SetupGet(s => s.Id).Returns(id);
            server.SetupGet(s => s.Description).Returns(name);
            server.SetupGet(s => s.Type).Returns(ServerType.GameServer);
            server.SetupGet(s => s.ServerState).Returns(state);
            return server.Object;
        }
    }

    /// <summary>Verifies <see cref="S6Events"/> exposes route <c>/s6-events</c> and default tiers.</summary>
    [Test]
    public void RegistersRouteAndPersistsOwedRewardsAndHistory()
    {
        var routeAttr = typeof(S6Events)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/s6-events"));

        var cfg = new S6EventsConfiguration();
        Assert.That(cfg.Enabled, Is.False);
        Assert.That(cfg.CherryBlossomTiers, Has.Count.EqualTo(3));
        Assert.That(cfg.LuckyCoinTiers, Has.Count.EqualTo(3));

        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s6page-{Guid.NewGuid():N}.json");
        try
        {
            var store = S6EventsStore.Open(path);
            store.QueueOwedReward(new S6EventsOwedReward { LoginName = "acct1", Zen = 100_000, ReasonEn = "LMS" });
            store.RecordLmsWin(new S6EventsLmsWinEntry { CompletedAtUtc = DateTime.UtcNow, LoginName = "acct1", CharacterName = "Winner", Kills = 3 });
            var snap = store.Snapshot();
            Assert.That(snap.OwedRewards, Has.Count.EqualTo(1));
            Assert.That(snap.LmsHistory, Has.Count.EqualTo(1));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
