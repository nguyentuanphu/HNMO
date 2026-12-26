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

    /// <summary>Verifies the Mining card defaults to 255, clamps to [1, 255], updates the EN/VI summary, and saves custom caps.</summary>
    /// <param name="language">The UI language code (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void MiningCardShowsDefault255AndSavesRange1To255(string language)
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, S6EventsPlugIn, S6EventsConfiguration>(
            file => new S6EventsConfiguration { FileName = file },
            language);
        using (var setup = page.Persistence.CreateNewContext(page.Game))
        {
            page.AddItem(setup, 0, 41, "Pandora Pick");
        }

        var cut = page.Render<S6Events>("#s6-mining");
        var summary = cut.Find("#s6-mining .event-card__summary").TextContent;
        Assert.That(
            summary,
            Does.Contain(language == "vi"
                ? "Dùng ngọc để sửa cuốc tối đa 255 độ bền."
                : "Jewels repair the pick up to 255 durability."));

        var repairCapInput = cut.Find("#s6-mining input[type='number'][max='255']");
        Assert.Multiple(() =>
        {
            Assert.That(repairCapInput.GetAttribute("min"), Is.EqualTo("1"));
            Assert.That(repairCapInput.GetAttribute("max"), Is.EqualTo("255"));
            Assert.That(repairCapInput.GetAttribute("value"), Is.EqualTo("255"));
        });

        repairCapInput.Change("200");
        page.SaveAndCompare(cut, "button.btn-primary", c => c.MiningRepairMaxDurability = 200);
        Assert.That(cut.Find("#s6-mining .event-card__summary").TextContent, Does.Contain("200"));

        cut.Find("#s6-mining input[type='number'][max='255']").Change("300");
        page.Save(cut, "button.btn-primary");
        Assert.That(page.Saved.MiningRepairMaxDurability, Is.EqualTo(255));
    }
}
