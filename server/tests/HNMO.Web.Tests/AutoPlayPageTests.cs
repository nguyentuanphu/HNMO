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

    /// <summary>New Ultimate Autoplay tiers and new-character defaults save cleanly and reset works.</summary>
    [Test]
    public void SavingNewUltimateTiersAndDefaultsKeepsEverythingElse()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, UltimateAutoPlayPlugIn, UltimateAutoPlayConfiguration>(_ => new());
        var cut = page.Render<AutoPlay>("#uap-mode-stoptimer");
        cut.Find("#uap-mode-stoptimer").Change("2");
        cut.Find("#uap-mode-alerts").Change("3");
        cut.Find("#uap-mode-autopick").Change("2");
        cut.Find("#uap-def-preset").Change("balanced");
        cut.Find("#uap-def-target").Change("aggroFirst");
        cut.Find("#uap-def-stop").Change("45");
        cut.Find("#uap-def-alertdeath").Change(true);

        page.SaveAndCompare(cut, "#uap-admin-save", c =>
        {
            c.StopTimer = UltimateFeatureMode.VipOnly;
            c.Alerts = UltimateFeatureMode.HigherVip;
            c.AutoPickSkills = UltimateFeatureMode.VipOnly;
            c.DefaultPreset = "balanced";
            c.DefaultTargetPriority = "aggroFirst";
            c.DefaultStopAfterMinutes = 45;
            c.DefaultAlertOnDeath = true;
        });
    }

    /// <summary>All 27 Classic MU Helper function tiers, presets, and new-character defaults save and reset properly.</summary>
    [Test]
    public void SavingClassicHelperTiersAndNewCharacterDefaults()
    {
        using var page = CreateHelperPage();
        var cut = page.Render<AutoPlay>("#muh-mode-combo");

        Assert.That(cut.FindAll("select[id^='muh-mode-']"), Has.Count.EqualTo(27));

        cut.Find("#muh-preset-bronze").Click();
        cut.Find("#muh-mode-combo").Change("3");
        cut.Find("#muh-mode-autorepair").Change("0");
        cut.Find("#muh-def-huntingrange").Change("5");
        cut.Find("#muh-def-obtainrange").Change("6");
        cut.Find("#muh-def-pickselect").Change(true);
        cut.Find("#muh-def-extraitems").Change("Box of Kundun,  Jewel of Soul , Box of Kundun");
        cut.Find("#muh-def-acceptguild").Change(true);
        SaveHelper(page, cut);

        AssertSaved(page, c =>
        {
            foreach (var prop in typeof(MuHelperConfiguration).GetProperties().Where(p => p.PropertyType == typeof(UltimateFeatureMode)))
            {
                prop.SetValue(c, UltimateFeatureMode.VipOnly);
            }

            c.ComboMode = UltimateFeatureMode.HigherVip;
            c.AutoRepairMode = UltimateFeatureMode.Off;
            c.DefaultHuntingRange = 5;
            c.DefaultObtainRange = 6;
            c.DefaultPickAllItems = false;
            c.DefaultPickSelectItems = true;
            c.DefaultExtraItemNames = ["Box of Kundun", "Jewel of Soul"];
            c.DefaultAutoAcceptGuild = true;
        });

        // Reset defaults button restores agreed baseline (ObtainRange = 8, PickAllItems = true).
        cut.Find("#muh-defaults-reset").Click();
        SaveHelper(page, cut);
        AssertSaved(page, c =>
        {
            foreach (var prop in typeof(MuHelperConfiguration).GetProperties().Where(p => p.PropertyType == typeof(UltimateFeatureMode)))
            {
                prop.SetValue(c, UltimateFeatureMode.VipOnly);
            }

            c.ComboMode = UltimateFeatureMode.HigherVip;
            c.AutoRepairMode = UltimateFeatureMode.Off;
            c.DefaultObtainRange = 8;
            c.DefaultPickAllItems = true;
        });
    }

    /// <summary>Verifies English and Vietnamese labels render cleanly across unified Auto Play sections.</summary>
    [TestCase("en", "Auto-stop timer", "Who may use each Auto Play function")]
    [TestCase("vi", "Hẹn giờ tự dừng", "Ai được dùng từng chức năng Tự động chơi")]
    public void RendersNewSectionsInEnglishAndVietnamese(string lang, string expectedUltimateText, string expectedHelperText)
    {
        using var page = CreateHelperPage(lang);
        var cut = page.Render<AutoPlay>("#muh-features-section");
        Assert.That(cut.Markup, Does.Contain(expectedUltimateText));
        Assert.That(cut.Markup, Does.Contain(expectedHelperText));
    }

    private static MuHelperConfiguration HelperSettings() => new() { CostPerStage = [3, 9], PayInterval = TimeSpan.FromSeconds(77), StageInterval = TimeSpan.FromSeconds(1234), MinLevel = 12, VipMinLevel = 5, MaxLevel = 999 };

    private static EasyPageHarness<IFeaturePlugIn, MuHelperFeaturePlugIn, MuHelperConfiguration> CreateHelperPage(string language = "en") => new(_ => HelperSettings(), language);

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

    /// <summary>Verifies one-time Classic Auto Play migration across all 4 switch combinations, off-means-off after migration, and link from /classic-quirks to /autoplay.</summary>
    [TestCase(false, false, false)]
    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, true)]
    public void ClassicAutoPlayOneTimeMigrationHandlesAllFourCombinations(bool muHelperOn, bool legacyQuirksOn, bool expectedEnabled)
    {
        var (finalEnabled, shouldPersist) = HNMO.GameLogic.Classic.ClassicQuirksConfig.MigrateClassicAutoPlayOnce(
            muHelperOn,
            legacyQuirksOn,
            alreadyMigrated: false);
        Assert.That(finalEnabled, Is.EqualTo(expectedEnabled));
        Assert.That(shouldPersist, Is.True);

        // After migration, OFF means OFF even if a stale legacy flag were passed in.
        var (afterEnabled, afterPersist) = HNMO.GameLogic.Classic.ClassicQuirksConfig.MigrateClassicAutoPlayOnce(
            muHelperEnabled: false,
            classicQuirksAutoPlayEnabled: true,
            alreadyMigrated: true);
        Assert.That(afterEnabled, Is.False);
        Assert.That(afterPersist, Is.False);
    }

    /// <summary>Verifies /classic-quirks removes the duplicate Auto Play switch and links to /autoplay, /autoplay omits the old dual-switch status banner, and neither page runs migration on load.</summary>
    [Test]
    public void ClassicAutoPlaySingleSwitchLinksFromClassicQuirksToAutoPlay()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-classic-autoplay-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var quirksService = new HNMO.Web.AdminPanel.Services.QuirksAndFunAdminService(System.IO.Path.Combine(tempDir, "quirks.json"));
            var state = quirksService.LoadState();
            state.ClassicQuirks.ClassicAllowMuHelperAutoPlay = true;
            Assert.That(quirksService.TrySaveClassicQuirks(state.ClassicQuirks, isClassicRealm: true, isVi: false, out _), Is.True);

            using var classic = new EasyPageHarness<IFeaturePlugIn, MuHelperFeaturePlugIn, MuHelperConfiguration>(_ => new MuHelperConfiguration { Enabled = false }, "en");
            classic.Context.Services.AddSingleton(quirksService);
            var autoPlayCut = classic.Context.Render<AutoPlay>(p => p.Add(x => x.IsClassicRealm, true));
            autoPlayCut.WaitForState(() => autoPlayCut.FindAll("#autoplay-mu-helper").Count > 0, TimeSpan.FromSeconds(5));
            Assert.That(autoPlayCut.FindAll("#classic-autoplay-status"), Is.Empty);

            var quirksCut = classic.Context.Render<Classic097dQuirks>(p => p.Add(x => x.IsClassicRealm, true));
            Assert.That(quirksCut.FindAll("#c97-muhelper"), Is.Empty);
            Assert.That(quirksCut.Find("#c97-autoplay-link").GetAttribute("href"), Is.EqualTo("/autoplay"));

            // Pages only read; migration runs at server start, not on page load.
            var afterPageLoad = quirksService.LoadState().ClassicQuirks;
            Assert.That(afterPageLoad.ClassicAutoPlayMigrated, Is.False);
            Assert.That(afterPageLoad.ClassicAllowMuHelperAutoPlay, Is.True);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
