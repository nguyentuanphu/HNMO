// <copyright file="AutoPlayPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The admin page <see cref="AutoPlay"/>.
/// </summary>
[TestFixture]
public class AutoPlayPageTests
{
    /// <summary>Changing who may use one function keeps the rest.</summary>
    [Test]
    public void SavingTheWindowKeepsEverythingElse()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, UltimateAutoPlayPlugIn, UltimateAutoPlayConfiguration>(
            _ => new UltimateAutoPlayConfiguration { Enabled = false, Patrol = UltimateFeatureMode.Free, BossFocus = UltimateFeatureMode.Off });
        var cut = page.Render<AutoPlay>("#uap-mode-extras");
        Assert.That(cut.Find("#uap-on").HasAttribute("checked"), Is.False);
        cut.Find("#uap-mode-extras").Change("1");
        page.SaveAndCompare(cut, "#uap-admin-save", c => c.ExtrasTown = UltimateFeatureMode.Free);
    }

    /// <summary>Changing one price of the MU Helper keeps the rest, also times which are no full minutes.</summary>
    [Test]
    public void SavingTheHelperKeepsEverythingElse()
    {
        using var page = CreateHelperPage();
        var cut = page.Render<AutoPlay>("#muh-price-1");
        cut.Find("#muh-price-1").Change("77");
        SaveHelper(page, cut);
        AssertSaved(page, c => c.CostPerStage[1] = 77);
    }

    /// <summary>Prices can be added and removed, and the switch turns the helper off with its own setting.</summary>
    [Test]
    public void PricesAndSwitchOfTheHelper()
    {
        using var page = CreateHelperPage();
        var cut = page.Render<AutoPlay>("#muh-price-1");
        cut.Find("#muh-price-add").Click();
        cut.Find("#muh-prices button").Click();
        cut.Find("#autoplay-mu-helper input[type=checkbox]").Change(false);
        SaveHelper(page, cut);
        AssertSaved(page, c =>
        {
            c.CostPerStage.Add(9);
            c.CostPerStage.RemoveAt(0);
            c.Enabled = false;
        });
        Assert.That(page.PlugIn.IsActive, Is.True, "a plug-in which is off would lose its settings");
    }

    private static MuHelperConfiguration HelperSettings() => new() { CostPerStage = [3, 9], PayInterval = TimeSpan.FromSeconds(77), StageInterval = TimeSpan.FromSeconds(1234), MinLevel = 12, VipMinLevel = 5, MaxLevel = 999 };

    private static EasyPageHarness<IFeaturePlugIn, MuHelperFeaturePlugIn, MuHelperConfiguration> CreateHelperPage() => new(_ => HelperSettings());

    private static void SaveHelper(EasyPageHarness<IFeaturePlugIn, MuHelperFeaturePlugIn, MuHelperConfiguration> page, IRenderedComponent<AutoPlay> cut)
    {
        var before = page.PlugIn.CustomConfiguration;
        cut.Find("#autoplay-mu-helper button.btn-primary").Click();
        cut.WaitForState(() => page.PlugIn.CustomConfiguration != before, TimeSpan.FromSeconds(10));
    }

    private static void AssertSaved(EasyPageHarness<IFeaturePlugIn, MuHelperFeaturePlugIn, MuHelperConfiguration> page, Action<MuHelperConfiguration> change)
    {
        var expected = HelperSettings();
        change(expected);
        Assert.That(JsonSerializer.Serialize(page.PlugIn.GetConfiguration<MuHelperConfiguration>(new ByDataSourceReferenceHandler(page.Context.Services.GetRequiredService<IDataSource<GameConfiguration>>()))), Is.EqualTo(JsonSerializer.Serialize(expected)));
    }
}
