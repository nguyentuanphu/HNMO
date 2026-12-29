// <copyright file="InventoryPowerUpsAndCharmsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Items;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Map;
using static HNMO.GameLogic.Tests.Bridge.ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests serialized inventory power-up recalculation, read-safe snapshots, and bag charm scoping rules.</summary>
[TestFixture]
internal sealed class InventoryPowerUpsAndCharmsTests : ActionTestBase
{
    /// <summary>Concurrent equip/unequip/refresh calls produce no exceptions, keep snapshots isolated, and leave exact bonuses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InventoryStorageAndAttributeRefreshStayConsistentUnderConcurrencyAsync()
    {
        var configuration = new Model.GameConfiguration();
        var characterClass = new Model.CharacterClass();
        characterClass.AttributeCombinations.Add(new Model.AttributeRelationship(Stored(Stats.DefenseFinal), 1, Stored(Stats.DefenseBase)) { Id = Guid.NewGuid() });
        var character = new Model.Character { CharacterClass = characterClass, Inventory = new Model.ItemStorage() };
        var inventory = new InventoryStorage(character.Inventory, 0);
        var factory = new ItemPowerUpFactory(configuration, new ResolvedItemStatProfile(configuration));
        using var attributes = new ItemAwareAttributeSystem(null, character, configuration, inventory, factory, new TestLogger());

        var armor = Armor(40);
        var initialSnapshot = inventory.EquippedItems;
        Assert.That(initialSnapshot, Is.Empty);

        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var readers = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            try
            {
                for (var i = 0; i < 100; i++)
                {
                    var snapshot = inventory.EquippedItems;
                    _ = snapshot.Count;
                    attributes.Refresh(armor);
                }
            }
            catch (Exception ex)
            {
                errors.Enqueue(ex);
            }
        }));

        var writers = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < 50; i++)
                {
                    await inventory.AddItemAsync(3, armor).ConfigureAwait(false);
                    await inventory.RemoveItemAsync(armor).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                errors.Enqueue(ex);
            }
        });

        await Task.WhenAll([.. readers, writers]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(errors, Is.Empty);
            Assert.That(initialSnapshot, Is.Empty, "Previously captured snapshot must not mutate.");
            Assert.That(inventory.EquippedItems, Is.Empty);
            Assert.That(attributes[Stats.DefenseFinal], Is.EqualTo(0f));
        });

        await inventory.AddItemAsync(3, armor).ConfigureAwait(false);
        var equippedSnapshot = inventory.EquippedItems;
        await inventory.RemoveItemAsync(armor).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(equippedSnapshot, Has.Count.EqualTo(1));
            Assert.That(inventory.EquippedItems, Is.Empty);
            Assert.That(attributes[Stats.DefenseFinal], Is.EqualTo(0f));
        });
    }

    /// <summary>Bag charms grant bonuses only inside the bag (not personal store, equipped, pentagram, vault, or unslotted) and cap at 1 copy by default.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BagCharmsApplyOnlyInBagAndDefaultToMaxOneCopyAsync()
    {
        var plugin = new TalismansAndStatConsumablesPlugIn
        {
            Configuration = new()
            {
                Talismans =
                [
                    new()
                    {
                        ItemGroup = 13,
                        ItemNumber = 81,
                        NameEn = "Guardian Talisman",
                        NameVi = "Bùa Hộ Mệnh",
                        StackCopies = false,
                        MaxStacks = 1,
                        BonusDefense = 50,
                    },
                ],
            },
        };

        var charmDef = this.Kind();
        (charmDef.Group, charmDef.Number, charmDef.Width, charmDef.Height, charmDef.IsActive) = (13, 81, 1, 1, true);

        var baseline = this.Player.Attributes![Stats.DefenseBase];

        // Personal store slot (204) grants nothing.
        var shopItem = new Model.Item { Id = Guid.NewGuid(), Definition = charmDef, ItemSlot = 204, Durability = 1 };
        this.Player.SelectedCharacter!.Inventory!.Items.Add(shopItem);
        await plugin.ItemMovedAsync(this.Player, shopItem).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseline));
        this.Player.SelectedCharacter.Inventory.Items.Remove(shopItem);

        // Pentagram slot (236) grants nothing.
        var pentagramItem = new Model.Item { Id = Guid.NewGuid(), Definition = charmDef, ItemSlot = EquipmentSlots.PentagramSlot, Durability = 1 };
        this.Player.SelectedCharacter.Inventory.Items.Add(pentagramItem);
        await plugin.ItemMovedAsync(this.Player, pentagramItem).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseline));
        this.Player.SelectedCharacter.Inventory.Items.Remove(pentagramItem);

        // Equipped slot (3) grants nothing.
        var equippedItem = new Model.Item { Id = Guid.NewGuid(), Definition = charmDef, Durability = 1 };
        await this.Player.Inventory!.AddItemAsync(3, equippedItem).ConfigureAwait(false);
        await plugin.ItemMovedAsync(this.Player, equippedItem).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseline));
        await this.Player.Inventory.RemoveItemAsync(equippedItem).ConfigureAwait(false);

        // Two copies inside the bag grant bonus exactly once (default StackCopies = false, MaxStacks = 1).
        var bagItem1 = new Model.Item { Id = Guid.NewGuid(), Definition = charmDef, Durability = 1 };
        var bagItem2 = new Model.Item { Id = Guid.NewGuid(), Definition = charmDef, Durability = 1 };
        await this.Player.Inventory.AddItemAsync(12, bagItem1).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(13, bagItem2).ConfigureAwait(false);
        await plugin.ItemMovedAsync(this.Player, bagItem2).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseline + 50f));

        // Removing both removes the bonus cleanly.
        await this.Player.Inventory.RemoveItemAsync(bagItem1).ConfigureAwait(false);
        await this.Player.Inventory.RemoveItemAsync(bagItem2).ConfigureAwait(false);
        await plugin.ItemMovedAsync(this.Player, bagItem2).ConfigureAwait(false);
        Assert.That(this.Player.Attributes[Stats.DefenseBase], Is.EqualTo(baseline));
    }

    private static Model.Item Armor(int defense)
    {
        var definition = Definition(3);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.DefenseBase, defense));
        return Item(definition);
    }
}
