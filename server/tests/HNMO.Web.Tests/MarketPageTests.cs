// <copyright file="MarketPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Tests of the settings on the <see cref="Market"/> page.
/// </summary>
[TestFixture]
public class MarketPageTests
{
    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<Market>("#market-fee");
        cut.Find("#market-fee").Change("7.5");
        page.SaveAndCompare(cut, "#market-save", c =>
        {
            c.FeePercent = 7.5;
            c.ClassicOptInMigrated = true;
        });
    }

    /// <summary>The NPC and the forbidden items are chosen by name; an unknown item stays in the list.</summary>
    [Test]
    public void NpcAndForbiddenItemsAreChosenByName()
    {
        using var page = CreatePage();
        var cut = page.Render<Market>("#market-fee");
        Assert.That(cut.Find("#market-banned").TextContent, Does.Contain("Unknown in this season"));
        page.Choose(cut, "market-npc", "Julia");
        page.Choose(cut, "market-banned-add", "Kris");
        page.SaveAndCompare(cut, "#market-save", c =>
        {
            c.MarketNpcNumber = 547;
            c.BannedItems.Add("0:0");
            c.ClassicOptInMigrated = true;
        });
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, MarketPlugIn, MarketConfiguration> CreatePage(string language = "en")
    {
        var page = new EasyPageHarness<IPlayerStateChangedPlugIn, MarketPlugIn, MarketConfiguration>(
            file => new MarketConfiguration { FileName = file, FeePercent = 2.5, AllowWCoinP = true, AccessFee = 7, BuyerAccessFee = 3, MarketNpcNumber = 9999, MaxAuditEntries = 321, BannedItems = ["15:499"] },
            language);
        page.AddNpc(547, "Julia");
        return page;
    }
}
