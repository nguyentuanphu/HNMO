// <copyright file="InventoryStoragePowerUpConcurrencyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using static HNMO.DataModel.InventoryConstants;

/// <summary>
/// The power-ups of the equipped items are updated by several threads, e.g. when several monsters which hit the same
/// player at the same time wear out the equipment.
/// </summary>
[TestFixture]
public class InventoryStoragePowerUpConcurrencyTests
{
    /// <summary>Many updates at the same time neither throw nor lose or double the power-ups of an item.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UpdatesAtTheSameTimeKeepOnePowerUpPerItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var storage = player.Inventory!.AsInventoryStorage!;
        var attributes = player.Attributes!;
        var initialValue = attributes[Stats.AttackDamageIncrease];
        var first = CreateItem(player, 10);
        var second = CreateItem(player, 20);
        Assert.That(await player.Inventory.AddItemAsync(Ring1Slot, first).ConfigureAwait(false), Is.True);
        Assert.That(await player.Inventory.AddItemAsync(Ring2Slot, second).ConfigureAwait(false), Is.True);

        await RunAtTheSameTimeAsync(index => storage.RaiseEquippedItemsChangedAsync(index % 2 == 0 ? first : second, true, true)).ConfigureAwait(false);

        AssertOnePowerUpPerItem(attributes, first, second);
        Assert.That(attributes[Stats.AttackDamageIncrease], Is.EqualTo(initialValue + 30).Within(0.001f), "the value of both items, once");
    }

    /// <summary>The refresh of an item after a change of the passive skills doesn't get mixed up with an update of its durability.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARefreshDuringAnUpdateKeepsOnePowerUpPerItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var storage = player.Inventory!.AsInventoryStorage!;
        var attributes = player.Attributes!;
        var initialValue = attributes[Stats.AttackDamageIncrease];
        var item = CreateItem(player, 10);
        Assert.That(await player.Inventory.AddItemAsync(Ring1Slot, item).ConfigureAwait(false), Is.True);

        await RunAtTheSameTimeAsync(index =>
        {
            if (index % 2 == 0)
            {
                return storage.RaiseEquippedItemsChangedAsync(item, true, true);
            }

            storage.RefreshEquippedItemPowerUps(item);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        AssertOnePowerUpPerItem(attributes, item);
        Assert.That(attributes[Stats.AttackDamageIncrease], Is.EqualTo(initialValue + 10).Within(0.001f), "the value of the item, once");
    }

    /// <summary>A pet which levels up while the durability of the equipment changes has the power-up of its new level.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APetWhichLevelsUpDuringAnUpdateHasTheValueOfItsLevelAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var storage = player.Inventory!.AsInventoryStorage!;
        var pet = player.PersistenceContext.CreateNew<Item>();
        pet.Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 13, Number = 4, Width = 1, Height = 1, MaximumItemLevel = 200, PetExperienceFormula = "level * 20" };
        pet.Durability = 1;
        Assert.That(await player.Inventory.AddItemAsync(PetSlot, pet).ConfigureAwait(false), Is.True);
        var plugIn = new PetExperiencePlugIn();

        await RunAtTheSameTimeAsync((thread, _) => thread == 0
            ? plugIn.PlayerGainedExperienceAsync(player, 100, null!, false)
            : storage.RaiseEquippedItemsChangedAsync(pet, true, true)).ConfigureAwait(false);

        Assert.That(pet.Level, Is.EqualTo(200));
        AssertOnePowerUpPerItem(player.Attributes!, pet);
        Assert.That(player.Attributes![Stats.HorseLevel], Is.EqualTo(200));
    }

    /// <summary>A charm in the bag keeps one power-up while other items move and the equipment wears out.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ACharmInTheBagKeepsOnePowerUpDuringOtherUpdatesAsync()
    {
        const int charmCount = 20;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var storage = player.Inventory!.AsInventoryStorage!;
        var attributes = player.Attributes!;
        var initialValue = attributes[Stats.AttackDamageIncrease];
        var ring = CreateItem(player, 10);
        Assert.That(await player.Inventory.AddItemAsync(Ring1Slot, ring).ConfigureAwait(false), Is.True);
        var charms = Enumerable.Range(0, charmCount).Select(_ => CreateItem(player, 1, isCharm: true)).ToArray();
        foreach (var charm in charms)
        {
            Assert.That(await player.Inventory.AddItemAsync(charm).ConfigureAwait(false), Is.True);
        }

        // An item which isn't in the storage: its removal only updates the charms.
        var other = CreateItem(player, 0);
        other.ItemSlot = (byte)(FirstExtensionItemSlotIndex - 1);
        await RunAtTheSameTimeAsync((thread, i) =>
        {
            if (thread % 2 == 0)
            {
                return storage.RaiseEquippedItemsChangedAsync(ring, true, true);
            }

            // Each thread has its own charm, which breaks and is repaired.
            charms[thread].Durability = i % 2;
            return storage.RemoveItemAsync(other);
        }).ConfigureAwait(false);

        AssertOnePowerUpPerItem(attributes, [ring, .. charms]);
        Assert.That(attributes[Stats.AttackDamageIncrease], Is.EqualTo(initialValue + 10 + charmCount).Within(0.001f), "the value of each item, once");
    }

    private static void AssertOnePowerUpPerItem(ItemAwareAttributeSystem attributes, params Item[] items)
    {
        Assert.That(attributes.ItemPowerUps.Keys, Is.EquivalentTo(items));
        foreach (var item in items)
        {
            Assert.That(attributes.ItemPowerUps[item], Has.Count.EqualTo(1));
        }
    }

    private static Task RunAtTheSameTimeAsync(Func<int, ValueTask> update) => RunAtTheSameTimeAsync((thread, i) => update(thread + i));

    private static async Task RunAtTheSameTimeAsync(Func<int, int, ValueTask> update)
    {
        const int threadCount = 8;
        const int updatesPerThread = 500;
        using var barrier = new Barrier(threadCount);
        var threads = Enumerable.Range(0, threadCount)
            .Select(thread => Task.Factory.StartNew(
                () =>
                {
                    barrier.SignalAndWait();
                    for (var i = 0; i < updatesPerThread; i++)
                    {
                        // The updates of the test complete synchronously: there is no observer to send anything to.
                        update(thread, i).AsTask().GetAwaiter().GetResult();
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();
        await Task.WhenAll(threads).ConfigureAwait(false);
    }

    private static Item CreateItem(Player player, float value, bool isCharm = false)
    {
        var definition = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Width = 1,
            Height = 1,
            ItemSlot = isCharm ? null : new HNMO.Persistence.BasicModel.ItemSlotType(),
        };
        definition.BasePowerUpAttributes.Add(new HNMO.Persistence.BasicModel.ItemBasePowerUpDefinition
        {
            TargetAttribute = Stats.AttackDamageIncrease,
            BaseValue = value,
            AggregateType = AggregateType.AddRaw,
        });

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 1;
        return item;
    }
}
