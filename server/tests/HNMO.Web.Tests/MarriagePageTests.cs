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

    private static EasyPageHarness<IPlayerStateChangedPlugIn, MarriagePlugIn, MarriageConfiguration> CreatePage(string language = "en")
    {
        var page = new EasyPageHarness<IPlayerStateChangedPlugIn, MarriagePlugIn, MarriageConfiguration>(
            file => new MarriageConfiguration { FileName = file, MinimumLevel = 77, CeremonyMapNumber = 250, AllowSpouseWarp = false, DefaultTitleEn = "With {spouse}", RemarryCooldownHours = 5 },
            language);
        page.AddMap(3, "Noria");
        return page;
    }
}
