// <copyright file="QolSettingsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// Admin page route and configuration defaults check for <see cref="QolSettings"/>.
/// </summary>
[TestFixture]
public class QolSettingsPageTests
{
    /// <summary>Verifies <see cref="QolSettings"/> exposes route <c>/qol-settings</c> and disabled defaults.</summary>
    [Test]
    public void RegistersRouteAndDefaults()
    {
        var routeAttr = typeof(QolSettings)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/qol-settings"));

        var cfg = new QolConfiguration();
        Assert.That(cfg.Enabled, Is.False);
        Assert.That(cfg.MiningEnabled, Is.False);
        Assert.That(cfg.MiningRewards, Is.Not.Empty);
    }

    /// <summary>Changing one value keeps the rest, also items and maps this season doesn't have.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<QolSettings>("#qol-wait");
        cut.Find("#qol-wait").Change("45");
        page.SaveAndCompare(cut, "#qol-save", c => c.MiningCooldownSeconds = 45);
    }

    /// <summary>The one switch changes nothing until the host uses it, then sets what the game needs.</summary>
    [Test]
    public void OneSwitchTurnsTheCommandsOn()
    {
        using var page = CreatePage();
        page.PlugIn.IsActive = false;
        var cut = page.Render<QolSettings>("#qol-on");
        cut.Find("#qol-on").Change(true);
        page.SaveAndCompare(cut, "#qol-save", c => c.Enabled = true);
        Assert.That(page.PlugIn.IsActive, Is.True);
    }

    /// <summary>Finds, maps and the tool are chosen by name.</summary>
    [Test]
    public void FindsMapsAndToolAreChosenByName()
    {
        using var page = CreatePage();
        page.AddMap(7, "Atlans");
        var cut = page.Render<QolSettings>("#qol-wait");
        page.Choose(cut, "qol-pick", "Kris");
        page.Choose(cut, "qol-maps-add", "Atlans");
        page.Choose(cut, "qol-r-0-item", "Jewel of Soul");
        page.Choose(cut, "qol-add", "Jewel of Bless");
        page.SaveAndCompare(cut, "#qol-save", c =>
        {
            (c.MiningRequiredItemGroup, c.MiningRequiredItemNumber) = (0, 0);
            c.MiningAllowedMapNumbers.Add(7);
            (c.MiningRewards[0].ItemGroup, c.MiningRewards[0].ItemNumber, c.MiningRewards[0].NameEn, c.MiningRewards[0].NameVi) = (14, 14, "Jewel of Soul", "Jewel of Soul");
            c.MiningRewards.Add(new MiningRewardEntry { Weight = 1, ItemGroup = 14, ItemNumber = 13, NameEn = "Jewel of Bless", NameVi = "Jewel of Bless" });
        });
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, QolPlugIn, QolConfiguration> CreatePage() => new(file => new QolConfiguration
    {
        FileName = file,
        ServerInfoEnabled = false,
        MiningRequiredItemGroup = 15,
        MiningRequiredItemNumber = 499,
        MiningAllowedMapNumbers = [0, 999],
        MiningRewards = [new() { Weight = 3, NameEn = "A", NameVi = "B", Zen = 12 }, new() { Weight = 0, NameEn = "C", NameVi = "D", ItemGroup = 15, ItemNumber = 498 }],
    });
}
