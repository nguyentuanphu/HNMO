// <copyright file="PartyOptionsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PartyOptions;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>Tests of the page <see cref="PartyOptions"/>.</summary>
[TestFixture]
public class PartyOptionsPageTests
{
    /// <summary>Everything else stays when one value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<PartyOptions>("#po-len");
        cut.Find("#po-len").Change("9");
        page.SaveAndCompare(cut, "#po-save", c => c.MaxPasswordLength = 9);
    }

    /// <summary>Spots are added and removed one by one; a typed name is saved without pressing "Add".</summary>
    [Test]
    public void SpotsAreAddedAndRemoved()
    {
        using var page = CreatePage("vi");
        var cut = page.Render<PartyOptions>("#po-len");
        cut.FindAll(".po-spot-name button")[0].Click();
        cut.Find("#po-newspot").Change("Tarkan 2");
        cut.Find("#po-addspot").Click();
        cut.Find("#po-newspot").Change("icarus, Aida");
        Assert.That(cut.Find(".event-card__summary").TextContent, Does.Contain("trưởng nhóm đăng tìm người"));
        page.SaveAndCompare(cut, "#po-save", c => c.HuntingSpots = ["Icarus", "Tarkan 2", "Aida"]);
    }

    private static EasyPageHarness<IPeriodicTaskPlugIn, PartyOptionsPlugIn, PartyOptionsConfiguration> CreatePage(string language = "en") =>
        new(file => new PartyOptionsConfiguration { FileName = file, MaxPasswordLength = 5, HuntingSpots = ["Devias", "Icarus"] }, language);
}
