// <copyright file="DurabilityDecayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the wear of what is worn, by time.</summary>
[TestFixture]
internal sealed class DurabilityDecayTests : GameContextTestBase
{
    private readonly DurabilityDecayPlugIn _plugIn = new();

    /// <summary>How much durability is lost in a second.</summary>
    /// <param name="group">The group of the item.</param>
    /// <param name="number">The number of the item.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="level">The level of the item.</param>
    /// <param name="column">Where the player stands. The first ten columns are safe.</param>
    /// <param name="hits">The setting.</param>
    /// <param name="longer">What a skill of the player adds.</param>
    /// <param name="expected">The number of seconds for one point; 0 for never.</param>
    /// <returns>The task.</returns>
    [TestCase(13, 8, 10, 0, 100, 564, 0f, 5650)]
    [TestCase(13, 8, 10, 0, 100, 0, 0f, 5650)]
    [TestCase(13, 8, 10, 0, 100, 1, 0f, 20)]
    [TestCase(13, 12, 9, 0, 100, 564, 0f, 5650)]
    [TestCase(13, 12, 9, 0, 5, 564, 0f, 0)]
    [TestCase(13, 8, 11, 0, 5, 564, 0f, 0)]
    [TestCase(12, 0, 7, 0, 100, 564, 0f, 5650)]
    [TestCase(12, 0, 7, 0, 5, 564, 0f, 5650)]
    [TestCase(13, 8, 10, 0, 100, 564, 100f, 6650)]
    [TestCase(13, 8, 10, 0, 100, 564, -100f, 5650)]
    [TestCase(13, 8, 10, 0, 100, 100, 0f, 1010)]
    [TestCase(13, 20, 10, 0, 100, 564, 0f, 90)]
    [TestCase(13, 20, 10, 1, 100, 564, 0f, 0)]
    [TestCase(13, 38, 9, 0, 100, 564, 0f, 90)]
    [TestCase(13, 38, 9, 0, 100, 630, 0f, 110)]
    [TestCase(13, 20, 10, 0, 100, 700, 0f, 110)]
    [TestCase(7, 1, 2, 0, 100, 564, 0f, 0)]
    public async Task WearAsync(byte group, short number, byte slot, byte level, byte column, double hits, float longer, int expected)
    {
        this.World.Configuration.HitsPerOneItemDurability = hits;
        this.World.StoredValues.Add((Stats.JewelryAndWingsDurationIncrease, longer));
        var (player, item) = await this.WearAsync(group, number, slot, level).ConfigureAwait(false);
        player.Position = new(column, 100);
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(30 - item.Durability, Is.EqualTo(expected == 0 ? 0 : 1d / expected).Within(1e-9));
    }

    /// <summary>What is in the bag stays as it is.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BagAsync()
    {
        var (_, item) = await this.WearAsync(13, 8, 12, 0).ConfigureAwait(false);
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(item.Durability, Is.EqualTo(30));
    }

    /// <summary>A ring at its end stays, except for one which transforms. That also goes on in a safe place.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndAsync()
    {
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this.World.PersistenceContextProvider);
        this.World.PersistenceContextProvider = proxy;
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create();
        this.World.Configuration.HitsPerOneItemDurability = 564;
        var (player, ring) = await this.WearAsync(13, 8, 10, 0).ConfigureAwait(false);
        var transformation = Item(13, 10, 11, 0);
        transformation.Definition!.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(Stats.TransformationSkin, 0));
        Assert.That(await player.Inventory!.AddItemAsync(11, transformation).ConfigureAwait(false), Is.True);
        (ring.Durability, transformation.Durability) = (0.0001, 1.03);
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((ring.Durability, transformation.Durability), Is.EqualTo((0d, 1.01)).Within(1e-9));

        player.Position = new(5, 100);
        transformation.Durability = 0.03;
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(player.Inventory.EquippedItems, Is.EquivalentTo(new[] { ring, transformation }));

        // An open window has a copy of the inventory.
        player.BackupInventory = new(player.Inventory);
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((transformation.Durability, player.Inventory.EquippedItems.Count), Is.EqualTo((0d, 2)));
        Assert.That(provider.Log, Does.Not.Contain(nameof(IContext.DeleteAsync)));
        player.BackupInventory = null;
        ((PlayerViews)player.ViewPlugIns).TakeLog();
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(player.Inventory.EquippedItems, Is.EqualTo(new[] { ring }));
        Assert.That(((PlayerViews)player.ViewPlugIns).TakeLog(), Does.Contain("removed 11"));
        Assert.That(provider.Log, Does.Contain(nameof(IContext.DeleteAsync)));
        Assert.That(events.Log, Is.EqualTo(new[] { $"{player.Name} lost 10, worn False" }));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    private static Item Item(byte group, short number, byte slot, byte level)
    {
        var definition = ModelBuilder.Definition(slot is 10 or 11 ? [10, 11] : [slot]);
        (definition.Group, definition.Number, definition.Width, definition.Height) = (group, number, 1, 1);
        if (slot == 7)
        {
            (definition.Width, definition.Height, definition.Durability) = (3, 2, 200);
        }

        var result = ModelBuilder.Item(definition, level);
        result.Durability = 30;
        return result;
    }

    private async Task<(Player Player, Item Item)> WearAsync(byte group, short number, byte slot, byte level)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var item = Item(group, number, slot, level);
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return (player, item);
    }
}
