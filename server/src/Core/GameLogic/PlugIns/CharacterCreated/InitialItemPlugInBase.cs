// <copyright file="InitialItemPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>A new character gets an item.</summary>
/// <param name="classNumber">The number of the class, or nothing if each class gets it.</param>
/// <param name="kind">The kind of the item.</param>
/// <param name="slot">The place in the inventory.</param>
/// <param name="level">The level of the item.</param>
/// <param name="durability">The durability, or nothing if it's the highest one.</param>
/// <remarks>Unconfirmed: an item which isn't in the configuration is left out without a word.</remarks>
public abstract class InitialItemPlugInBase(byte? classNumber, ItemIdentifier kind, int slot, byte level, byte? durability) : ICharacterCreatedPlugIn, IUsesConfiguredKind
{
    /// <inheritdoc />
    public ValueTask CharacterCreatedAsync(Player player, Character character)
    {
        if ((classNumber is null || character.CharacterClass?.Number == classNumber)
            && character.Inventory is { } inventory
            && this.Find(player.GameContext.Configuration) is { } definition)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            (item.Definition, item.Level, item.ItemSlot) = (definition, level, (byte)slot);
            item.Durability = durability ?? player.GameContext.ItemPrices.GetMaximumDurability(item);
            inventory.Items.Add(item);
        }

        return default;
    }

    /// <inheritdoc />
    string? IUsesConfiguredKind.GetMissingKind(GameConfiguration configuration) => this.Find(configuration) is null ? $"item {kind.Group}/{kind.Number}" : null;

    private ItemDefinition? Find(GameConfiguration configuration) => configuration.Items.FirstOrDefault(x => x.Group == kind.Group && x.Number == kind.Number);
}
