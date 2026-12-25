// <copyright file="MountsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Pages;

/// <summary>
/// The admin page <see cref="Mounts"/>.
/// </summary>
[TestFixture]
public class MountsPageTests
{
    /// <summary>Changing one value keeps the rest, also monsters, items and mounts which are unknown.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<Mounts>("#mc-chance");
        Assert.That(cut.Find("#mc-bosses").TextContent, Does.Contain("Unknown in this season"));
        Assert.That(cut.Find("#mc-1-prev").TextContent, Does.Contain("Unknown: gone"));
        cut.Find("#mc-chance").Change("33");
        page.SaveAndCompare(cut, "#mc-save", c => c.GoldenDropChancePercent = 33);
    }

    /// <summary>The item, the mount to give and a new mount are chosen by name.</summary>
    [Test]
    public void MountsAreChosenByName()
    {
        using var page = CreatePage();
        var cut = page.Render<Mounts>("#mc-chance");
        page.Choose(cut, "mc-0-item", "Kris");
        cut.Find("#mc-1-prev").Change("first");
        page.Choose(cut, "mc-add", "Jewel of Soul");
        page.SaveAndCompare(cut, "#mc-save", c =>
        {
            (c.Tiers[0].ItemGroup, c.Tiers[0].ItemNumber) = (0, 0);
            c.Tiers[1].PreviousTierId = "first";
            c.Tiers.Add(new MountTierDefinition { Id = "tier-3", NameEn = "Jewel of Soul", NameVi = "Jewel of Soul", ItemGroup = 14, ItemNumber = 14 });
        });
    }

    private static EasyPageHarness<IPlayerStateChangedPlugIn, MountChainPlugIn, MountChainConfiguration> CreatePage() => new(file => new MountChainConfiguration
    {
        FileName = file,
        GoldenDropChancePercent = 40,
        ShardsPerGoldenBoss = 7,
        GoldenMonsterNumbers = [43, 9999],
        Tiers =
        [
            new() { Id = "first", NameEn = "One", NameVi = "Một", ItemGroup = 15, ItemNumber = 499, ItemLevel = 3, ShardsRequired = 11, ZenCost = 12, ShardsOnSalvage = 13, PveDefenseBonus = 14, BonusExpPercent = 15, BonusZenPercent = 16 },
            new() { Id = "second", NameEn = "Two", NameVi = "Hai", ItemGroup = 13, ItemNumber = 2, PreviousTierId = "gone", PreviousMountsRequired = 2 },
        ],
    });
}
