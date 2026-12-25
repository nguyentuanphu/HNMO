// <copyright file="LuckyNumberPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Web.AdminPanel.Pages;

/// <summary>Tests for the page of the daily lucky number.</summary>
[TestFixture]
[NonParallelizable]
public sealed class LuckyNumberPageTests
{
    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<LuckyNumber>("#lucky-save");
        cut.Find("#lucky-max").Change("49");
        page.SaveAndCompare(cut, "#lucky-save", c => c.MaxNumber = 49);
    }

    /// <summary>Taking the item away keeps which item it was; the sentences follow the settings.</summary>
    [Test]
    public void ThePrizeAndTheTimeAreShownInWords()
    {
        using var page = CreatePage();
        var cut = page.Render<LuckyNumber>("#lucky-save");
        Assert.That(cut.Find("#lucky-lastdigit").TextContent, Does.Contain("3 × Jewel of Soul"));
        cut.Find("#lucky-time").Change("21:15");
        Assert.That(cut.Find("#lucky").TextContent, Does.Contain("21:15"));
        cut.FindAll("#lucky-lastdigit button").Single(b => b.TextContent.Contains("No item", StringComparison.Ordinal)).Click();
        Assert.That(cut.Find("#lucky-lastdigit").TextContent, Does.Not.Contain("Jewel of Soul"));
        page.SaveAndCompare(cut, "#lucky-save", c => (c.DrawTime, c.LastDigitJewelCount) = ("21:15", 0));
    }

    private static EasyPageHarness<IPeriodicTaskPlugIn, LuckyNumberPlugIn, LuckyNumberConfiguration> CreatePage() =>
        new(file => new LuckyNumberConfiguration
        {
            FileName = file,
            TimeZoneId = "Asia/Ho_Chi_Minh",
            DrawTime = "19:30",
            ExactMatchJewelGroup = 15,
            ExactMatchJewelNumber = 499,
            ExactMatchJewelCount = 50,
            LastDigitJewelGroup = 14,
            LastDigitJewelNumber = 14,
            LastDigitJewelCount = 3,
        });
}
