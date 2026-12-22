// <copyright file="ConfigurationTextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Tests the summaries of effects, drop groups, prices, crafting and skills.
/// </summary>
[TestFixture]
[SetCulture("vi-VN")]
internal class ConfigurationTextTests
{
    private static readonly ItemDefinition Blade = new() { Name = "Blade||vi=Kiếm" };

    [Test]
    public void MagicEffectShowsNameAndNumber()
    {
        Assert.That(new MagicEffectDefinition { Name = "Poison||vi=Độc", Number = 55 }.ToString(), Is.EqualTo("Độc (55)"));
        Assert.That(new MagicEffectDefinition { Number = -1 }.ToString(), Is.EqualTo(" (-1)"));
    }

    /// <summary>
    /// The text does not say whether the description is translated. The translation is unconfirmed.
    /// </summary>
    [Test]
    public void DropGroupShowsItsDescription()
    {
        Assert.That(new DropItemGroup { Description = "Jewels||vi=Ngọc" }.ToString(), Is.EqualTo("Ngọc"));
        Assert.That(new ItemDropItemGroup { Description = "Jewels||vi=Ngọc", MoneyAmount = 5 }.ToString(), Is.EqualTo("Ngọc"));
        Assert.That(new DropItemGroup().ToString(), Is.Empty);
    }

    /// <summary>The name of a price is converted and not translated, so that all its languages are visible.</summary>
    [Test]
    public void PriceShowsItsWholeName()
    {
        Assert.That(new ItemPriceDefinition { Name = "Wings||vi=Cánh" }.ToString(), Is.EqualTo("Wings||vi=Cánh"));
        Assert.That(new ItemPriceDefinition().ToString(), Is.Empty);
    }

    [Test]
    public void PriceOfALevelShowsBoth()
    {
        Assert.That(new ItemLevelPrice { Level = 13, Price = 12_000_000_000 }.ToString(), Is.EqualTo("+13: 12000000000"));
        Assert.That(new ItemLevelPrice().ToString(), Is.EqualTo("+0: 0"));
    }

    [Test]
    public void JewelMixShowsBothNames()
    {
        var single = new ItemDefinition { Name = "Bless||vi=Ước Nguyện", Number = 13, Group = 14 };
        var mixed = new ItemDefinition { Name = "Bless bundle||vi=Cụm Ước Nguyện" };

        Assert.That(new JewelMix { Number = 1, SingleJewel = single, MixedJewel = mixed }.ToString(), Is.EqualTo("Ước Nguyện <> Cụm Ước Nguyện"));
        Assert.That(new JewelMix { SingleJewel = single }.ToString(), Is.EqualTo("Ước Nguyện <> "));
        Assert.That(new JewelMix().ToString(), Is.EqualTo(" <> "));
    }

    [Test]
    public void SkillsAndCombosShowTheirNames()
    {
        Assert.That(new MasterSkillRoot { Name = "Left||vi=Trái" }.ToString(), Is.EqualTo("Trái"));
        Assert.That(new MasterSkillRoot().ToString(), Is.Null);
        Assert.That(new SkillComboDefinition { Name = "Combo||vi=Liên hoàn" }.ToString(), Is.EqualTo("Liên hoàn"));
        Assert.That(new SkillComboDefinition().ToString(), Is.Null);
        Assert.That(new SkillComboStep { Order = 2, Skill = new() { Name = "Slash||vi=Chém" } }.ToString(), Is.EqualTo("2 - Chém"));
        Assert.That(new SkillComboStep { IsFinalStep = true }.ToString(), Is.EqualTo("0 - "));
    }

    /// <summary>
    /// The text gives no form of the levels for a result. The form of the required items is used, which is unconfirmed.
    /// </summary>
    /// <param name="minimum">The minimum level.</param>
    /// <param name="maximum">The maximum level.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase(0, 0, "Kiếm")]
    [TestCase(4, 4, "Kiếm+4")]
    [TestCase(0, 4, "Kiếm+0~4")]
    [TestCase(2, 4, "Kiếm+2~4")]
    [TestCase(4, 0, "Kiếm+4~0")]
    public void CraftingResultShowsItemAndLevels(byte minimum, byte maximum, string expected)
    {
        var result = new ItemCraftingResultItem { ItemDefinition = Blade, RandomMinimumLevel = minimum, RandomMaximumLevel = maximum, Reference = 3, AddLevel = 1 };
        Assert.That(result.ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void CraftingResultWithoutItemShowsTheReference()
    {
        Assert.That(new ItemCraftingResultItem { Reference = 3, AddLevel = 1 }.ToString(), Is.EqualTo("Referenced item 3 will be modified."));
        Assert.That(new ItemCraftingResultItem { Reference = 3, RandomMinimumLevel = 1, RandomMaximumLevel = 2 }.ToString(), Is.EqualTo("Referenced item 3 will be modified.+1~2"));
        Assert.That(new ItemCraftingResultItem { ItemDefinition = new() }.ToString(), Is.Empty);
    }

    /// <summary>These types have no summary of their own.</summary>
    [Test]
    public void BuffAndCraftingShowTheirTypes()
    {
        Assert.That(new Buff().ToString(), Is.EqualTo("HNMO.DataModel.Configuration.Buff"));
        Assert.That(new ItemCrafting { Name = "Mix" }.ToString(), Is.EqualTo("HNMO.DataModel.Configuration.ItemCrafting.ItemCrafting"));
        Assert.That(new SimpleCraftingSettings().ToString(), Is.EqualTo("HNMO.DataModel.Configuration.ItemCrafting.SimpleCraftingSettings"));
    }
}
