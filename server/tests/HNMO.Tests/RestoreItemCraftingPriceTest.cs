// <copyright file="RestoreItemCraftingPriceTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The price for the removal of a harmony option has a value for each option level.
/// </summary>
[TestFixture]
public class RestoreItemCraftingPriceTest
{
    /// <summary>Levels above the price list cost as much as its last level.</summary>
    /// <param name="optionLevel">The level of the harmony option.</param>
    /// <param name="expectedPrice">The expected price.</param>
    [TestCase(0, 100_000)]
    [TestCase(13, 500_000)]
    [TestCase(14, 500_000)]
    [TestCase(15, 500_000)]
    public void EachOptionLevelHasAPrice(int optionLevel, int expectedPrice)
    {
        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>
        {
            new() { ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.HarmonyOption }, Level = optionLevel },
        });

        Assert.That(new TestRestoreItemCrafting().PriceOf(item.Object), Is.EqualTo(expectedPrice));
    }

    private sealed class TestRestoreItemCrafting : RestoreItemCrafting
    {
        public TestRestoreItemCrafting()
            : base(new BasicModel.SimpleCraftingSettings())
        {
        }

        public int PriceOf(Item item) => this.GetPrice(100, [new CraftingRequiredItemLink([item], new BasicModel.ItemCraftingRequiredItem())]);
    }
}
