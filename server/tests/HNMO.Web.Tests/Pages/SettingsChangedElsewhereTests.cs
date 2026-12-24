// <copyright file="SettingsChangedElsewhereTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Text.Json.Nodes;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Pages;

/// <summary>
/// Saving a settings page writes only what was changed on it, also when somebody else saved the same plug-in in the meantime.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SettingsChangedElsewhereTests
{
    /// <summary>What was changed elsewhere stays, with the switch, and can be saved over once the page shows it.</summary>
    [Test]
    public void AnotherValueChangedElsewhereStays()
    {
        using var page = CreatePage();
        var cut = page.Render<Market>("#market-fee");
        page.ChangeElsewhere(c => (c.AccessFee, c.BannedItems) = (99, ["15:499", "0:0"]));
        page.PlugIn.IsActive = false;

        cut.Find("#market-fee").Change("7.5");
        page.SaveAndCompare(cut, "#market-save", c => (c.FeePercent, c.AccessFee, c.BannedItems) = (7.5, 99, ["15:499", "0:0"]));
        Assert.That(page.PlugIn.IsActive, Is.False);
        cut.WaitForAssertion(() => Assert.That(cut.Find("#market-banned").TextContent, Does.Contain("Kris")));

        cut.Find("#market-fee").Change("8");
        page.SaveAndCompare(cut, "#market-save", c => (c.FeePercent, c.AccessFee, c.BannedItems) = (8, 99, ["15:499", "0:0"]));
    }

    /// <summary>The same value changed elsewhere isn't overwritten, and the input stays.</summary>
    /// <param name="language">The language.</param>
    /// <param name="message">The start of the message.</param>
    [TestCase("en", "Not saved. The same settings were changed somewhere else")]
    [TestCase("vi", "Chưa lưu. Cùng cài đặt này đã được đổi ở nơi khác")]
    public void TheSameValueChangedElsewhereIsRefused(string language, string message)
    {
        using var page = CreatePage(language);
        var cut = page.Render<Market>("#market-fee");
        page.ChangeElsewhere(c => c.FeePercent = 3);

        cut.Find("#market-fee").Change("7.5");
        page.SaveRefused(cut, "#market-save", message);
        Assert.That(cut.Find("#market-fee").GetAttribute("value"), Is.EqualTo("7.5"));
    }

    /// <summary>After a save the page holds what is stored, so the next saves work.</summary>
    [Test]
    public void SavingAgainAndAgainWorks()
    {
        using var page = CreatePage();
        var cut = page.Render<Market>("#market-fee");
        foreach (var fee in new[] { 7.5, 8, 2.5 })
        {
            cut.Find("#market-fee").Change(fee.ToString(CultureInfo.InvariantCulture));
            page.SaveAndCompare(cut, "#market-save", c => c.FeePercent = fee);
        }
    }

    /// <summary>A page which never reads its settings again after saving keeps what was changed elsewhere, too.</summary>
    [Test]
    public void TheLuckyNumberKeepsAnotherChange()
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, LuckyNumberPlugIn, LuckyNumberConfiguration>(file => new() { FileName = file, DrawTime = "19:30", LastDigitJewelCount = 3 });
        var cut = page.Render<LuckyNumber>("#lucky-save");
        page.ChangeElsewhere(c => c.LastDigitJewelCount = 9);
        cut.Find("#lucky-time").Change("21:15");
        page.SaveAndCompare(cut, "#lucky-save", c => (c.DrawTime, c.LastDigitJewelCount) = ("21:15", 9));
        page.ChangeElsewhere(c => c.DrawTime = "10:00");
        cut.Find("#lucky-time").Change("22:15");
        page.SaveRefused(cut, "#lucky-save", "Not saved.");
    }

    /// <summary>What can be merged, and what can't.</summary>
    /// <param name="read">What was read.</param>
    /// <param name="now">What is on the page.</param>
    /// <param name="stored">What is stored now.</param>
    /// <param name="merged">What is written; <see langword="null"/>, when it is refused.</param>
    [TestCase("""{"A":1,"B":1}""", """{"A":2,"B":1}""", """{"A":1,"B":3}""", """{"A":2,"B":3}""", TestName = "Two values")]
    [TestCase("""{"A":1}""", """{"A":2}""", """{"A":3}""", null, TestName = "The same value")]
    [TestCase("""{"A":1}""", """{"A":2}""", """{"A":2}""", """{"A":2}""", TestName = "The same change")]
    [TestCase("""{"D":{"x":1,"y":2}}""", """{"D":{"y":2}}""", """{"D":{"x":1,"y":5}}""", """{"D":{"y":5}}""", TestName = "A removed key")]
    [TestCase("""{"D":{"x":1}}""", """{"D":{}}""", """{"D":{"x":4}}""", null, TestName = "A removed key which was changed elsewhere")]
    [TestCase("""{"L":null,"A":1}""", """{"L":[],"A":2}""", """{"L":[7],"A":1}""", """{"L":[7],"A":2}""", TestName = "No list is an empty list")]
    [TestCase("""{"L":[1]}""", """{"L":[1,2]}""", """{"L":[1,3]}""", null, TestName = "The same list")]
    [TestCase("""{"L":[{"Id":"a","X":1,"Y":1}]}""", """{"L":[{"Id":"a","X":2,"Y":1}]}""", """{"L":[{"Id":"a","X":1,"Y":2}]}""", """{"L":[{"Id":"a","X":2,"Y":2}]}""", TestName = "The same entry with an id")]
    [TestCase("""{"L":[{"N":1,"C":1}]}""", """{"L":[{"N":1,"C":2}]}""", """{"L":[{"N":5,"C":1}]}""", null, TestName = "An entry without an id")]
    [TestCase("""{"I":{"$ref":"a"}}""", """{"I":{"$ref":"b"}}""", """{"I":{"$ref":"c"}}""", null, TestName = "The same reference")]
    [TestCase("""{"Fee":1}""", """{"Fee":2}""", """{"fee":1}""", """{"fee":2}""", TestName = "Another case of the name")]
    public void Merging(string read, string now, string stored, string? merged)
    {
        static JsonObject Parse(string json) => (JsonObject)JsonNode.Parse(json)!;
        var target = Parse(stored);
        var isSameCase = stored.Contains("fee", StringComparison.Ordinal);
        Assert.That(PlugInSettingsEdit.IsConflict(Parse(read), Parse(now), isSameCase ? Parse(read) : target), Is.EqualTo(merged is null));
        if (merged is not null)
        {
            PlugInSettings.WriteChanges(target, Parse(read), Parse(now));
            Assert.That(JsonNode.DeepEquals(target, Parse(merged)), Is.True, target.ToJsonString());
        }
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, MarketPlugIn, MarketConfiguration> CreatePage(string language = "en") => new(
        file => new MarketConfiguration { FileName = file, FeePercent = 2.5, AccessFee = 7, BannedItems = ["15:499"] },
        language);
}
