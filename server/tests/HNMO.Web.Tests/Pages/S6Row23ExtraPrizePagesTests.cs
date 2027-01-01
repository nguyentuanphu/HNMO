// <copyright file="S6Row23ExtraPrizePagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;

/// <summary>
/// bUnit coverage for Row 23 <see cref="ExtraEventPrize"/> controls on <see cref="S6Events"/>
/// (Christmas and Pandora mining; Rummy when running Season 9).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class S6Row23ExtraPrizePagesTests
{
    private CultureInfo _previousUi = null!;

    /// <summary>Captures UI culture before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousUi = CultureInfo.CurrentUICulture;

    /// <summary>Restores culture and clears test overrides.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUi;
        ArenaRules.ActiveForTests.Value = null;
        EventScheduleBook.IsArenaForTests.Value = null;
        ClassicRules.ActiveOverride = null;
    }

    /// <summary>
    /// Verifies Christmas and Pandora mining ExtraPrize controls render in EN and VI, save cleanly,
    /// and hide under both Classic and Arena.
    /// </summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void S6Events_Row23ExtraPrize_RendersSavesAndHidesInClassicAndArena(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, S6EventsPlugIn, S6EventsConfiguration>(
            file => new S6EventsConfiguration { FileName = file },
            language);
        using (var setup = page.Persistence.CreateNewContext(page.Game))
        {
            page.AddItem(setup, 0, 41, "Pandora Pick");
            var snowman = setup.CreateNew<HNMO.DataModel.Configuration.MonsterDefinition>();
            snowman.Number = 467;
            snowman.Designation = "Snowman";
            page.Game.Monsters.Add(snowman);
        }

        var cut = page.Render<S6Events>("#s6-xmas");
        cut.Find("#s6-xmas").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#s6-mining").TriggerEvent("ontoggle", EventArgs.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#s6-xmas-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s6-mining-extra-prize"), Has.Count.EqualTo(1));
        });

        cut.Find("#s6-xmas-extra-prize-enabled").Change(true);
        cut.Find("#s6-xmas-extra-prize-zen").Change("41000");
        cut.Find("#s6-mining-extra-prize-enabled").Change(true);
        cut.Find("#s6-mining-extra-prize-zen").Change("42000");

        cut.Find("button.btn-primary").Click();
        var saved = PlugInSettings.Parse<S6EventsConfiguration>(page.PlugIn.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That((saved.XMasExtraPrize.Enabled, saved.XMasExtraPrize.Zen), Is.EqualTo((true, 41_000)));
            Assert.That((saved.MiningExtraPrize.Enabled, saved.MiningExtraPrize.Zen), Is.EqualTo((true, 42_000)));
        });

        ClassicRules.ActiveOverride = true;
        var classicCut = page.Render<S6Events>("#s6-xmas");
        Assert.That(classicCut.FindAll("#s6-xmas-extra-prize, #s6-mining-extra-prize, #s6-rummy-extra-prize"), Is.Empty);

        ClassicRules.ActiveOverride = null;
        EventScheduleBook.IsArenaForTests.Value = true;
        var arenaCut = page.Render<S6Events>("#s6-xmas");
        Assert.That(arenaCut.FindAll(".extra-prize"), Is.Empty);
    }
}
