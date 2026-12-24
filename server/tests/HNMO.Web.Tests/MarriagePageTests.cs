// <copyright file="MarriagePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Tests of the <see cref="Marriage"/> page.
/// </summary>
[TestFixture]
public class MarriagePageTests
{
    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<Marriage>("#marriage-level");
        cut.Find("#marriage-level").Change("120");
        page.SaveAndCompare(cut, "#marriage-save", c => c.MinimumLevel = 120);
    }

    /// <summary>The map of the wedding is chosen by name, and the sentence names it at once.</summary>
    /// <param name="language">The language.</param>
    /// <param name="sentence">The sentence.</param>
    [TestCase("en", "Two players from level 77 can marry in Noria near 210, 23.")]
    [TestCase("vi", "Noria")]
    public void TheMapIsChosenByName(string language, string sentence)
    {
        using var page = CreatePage(language);
        var cut = page.Render<Marriage>("#marriage-level");
        page.Choose(cut, "marriage-map", "Noria");
        Assert.That(cut.Markup, Does.Contain(sentence));
        page.SaveAndCompare(cut, "#marriage-save", c => c.CeremonyMapNumber = 3);
    }

    /// <summary>The place of the wedding is chosen on the map; only its two numbers change, and a blocked one isn't taken.</summary>
    /// <param name="language">The language.</param>
    /// <param name="refusal">A part of the refusal.</param>
    [TestCase("en", "There is a wall here")]
    [TestCase("vi", "Chỗ này là tường")]
    public void ThePlaceIsChosenOnTheMap(string language, string refusal)
    {
        using var page = CreatePage(language);
        var terrain = new byte[3 + (256 * 256)];
        terrain[3 + 50 + (60 * 256)] = 4;
        page.AddMap(4, "Devias", terrain);
        var cut = page.Render<Marriage>("#marriage-level");
        page.Choose(cut, "marriage-map", "Devias");
        cut.Find("#marriage-place .map-place__value").Click();
        cut.Find("#marriage-place-x").Change("50");
        cut.Find("#marriage-place-y").Change("60");
        Assert.That(cut.Find(".map-place__note").TextContent, Does.Contain(refusal));
        cut.Find("#marriage-place-y").Change("61");
        Assert.That(cut.FindAll(".map-place__note"), Is.Empty);
        cut.Find(".map-place__close").Click();
        page.SaveAndCompare(cut, "#marriage-save", c => (c.CeremonyMapNumber, c.CeremonyX, c.CeremonyY) = (4, 50, 61));
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, MarriagePlugIn, MarriageConfiguration> CreatePage(string language = "en")
    {
        var page = new EasyPageHarness<IPlayerStateChangedPlugIn, MarriagePlugIn, MarriageConfiguration>(
            file => new MarriageConfiguration { FileName = file, MinimumLevel = 77, CeremonyMapNumber = 250, AllowSpouseWarp = false, DefaultTitleEn = "With {spouse}", RemarryCooldownHours = 5 },
            language);
        page.AddMap(3, "Noria");
        return page;
    }
}
