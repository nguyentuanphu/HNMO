// <copyright file="ItemOwnPriceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.ItemDefinitions;
using HNMO.Persistence.InMemory;

/// <summary>
/// Behavioral tests for <see cref="ItemOwnPrice"/>.
/// </summary>
[TestFixture]
public class ItemOwnPriceTests
{
    /// <summary>
    /// Verifies that <see cref="ItemOwnPrice.Set"/> splits a shared price definition without
    /// changing sibling items, scales cleanly on repeated updates, and handles zero/invalid formulas.
    /// </summary>
    [Test]
    public void SetSplitsSharedDefinitionAndScalesCleanlyWithoutNesting()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var sharedPrice = context.CreateNew<ItemPriceDefinition>();
        sharedPrice.BasePriceFormula = "1000";
        sharedPrice.QuantityScaling = ItemPriceQuantityScaling.PerPiece;
        config.ItemPriceDefinitions.Add(sharedPrice);

        var sword = context.CreateNew<ItemDefinition>();
        sword.Group = 0;
        sword.Number = 1;
        sword.Name = "Sword";
        sword.Durability = 20;
        sword.PriceDefinition = sharedPrice;
        config.Items.Add(sword);

        var sibling = context.CreateNew<ItemDefinition>();
        sibling.Group = 0;
        sibling.Number = 2;
        sibling.Name = "Sibling";
        sibling.Durability = 20;
        sibling.PriceDefinition = sharedPrice;
        config.Items.Add(sibling);

        Assert.That(ItemOwnPrice.HasOwnPrice(sword), Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => ItemOwnPrice.Set(sword, 0, config, context));

        ItemOwnPrice.Set(sword, 2500, config, context);

        Assert.Multiple(() =>
        {
            Assert.That(ItemOwnPrice.HasOwnPrice(sword), Is.True);
            Assert.That(ItemOwnPrice.Get(sword), Is.EqualTo(2500));
            Assert.That(ItemOwnPrice.Get(sibling), Is.EqualTo(1000));
            Assert.That(sword.PriceDefinition, Is.Not.SameAs(sharedPrice));
        });

        // Second Set updates in place without nesting floor((floor(...))).
        var firstOwn = sword.PriceDefinition;
        ItemOwnPrice.Set(sword, 5000, config, context);

        Assert.Multiple(() =>
        {
            Assert.That(sword.PriceDefinition, Is.SameAs(firstOwn));
            Assert.That(ItemOwnPrice.Get(sword), Is.EqualTo(5000));
            Assert.That(firstOwn!.BasePriceFormula, Does.StartWith("floor((1000) * 5000 / "));
        });

        // Invalid formula returns 0 on Get and falls back to baseFormula "1" on Set.
        sibling.PriceDefinition = context.CreateNew<ItemPriceDefinition>();
        sibling.PriceDefinition.BasePriceFormula = "invalid(";
        Assert.That(ItemOwnPrice.Get(sibling), Is.EqualTo(0));

        ItemOwnPrice.Set(sibling, 750, config, context);
        Assert.That(ItemOwnPrice.Get(sibling), Is.EqualTo(750));
    }
}
