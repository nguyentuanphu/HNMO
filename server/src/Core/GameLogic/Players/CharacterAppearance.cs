// <copyright file="CharacterAppearance.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Describes how a character looks.</summary>
public static class CharacterAppearance
{
    /// <summary>Makes a lasting picture of a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="storage">Where it's stored.</param>
    /// <returns>The picture.</returns>
    public static AppearanceData CreateFor(Player player, IContext storage)
    {
        var character = player.SelectedCharacter;
        Item[] items = [.. player.Inventory?.EquippedItems ?? []];
        var result = storage.CreateNew<AppearanceData>();
        result.CharacterClass = character?.CharacterClass;
        result.CharacterStatus = character?.CharacterStatus ?? default;
        result.Pose = character?.Pose ?? default;
        result.FullAncientSetEquipped = HasFullAncientSet(items);
        foreach (var item in items)
        {
            var picture = storage.CreateNew<ItemAppearance>();
            (picture.ItemSlot, picture.Definition, picture.Level) = (item.ItemSlot, item.Definition, item.Level);
            foreach (var type in GetVisibleOptions(item))
            {
                picture.VisibleOptions.Add(type);
            }

            result.EquippedItems.Add(picture);
        }

        return result;
    }

    /// <summary>Gets the kinds of options which others can see at an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The kinds.</returns>
    public static IEnumerable<ItemOptionType> GetVisibleOptions(Item item)
        => item.ItemOptions.Select(x => x.ItemOption?.OptionType).OfType<ItemOptionType>().Where(x => x.IsVisible).Distinct();

    /// <summary>Checks whether somebody wears all pieces of an ancient set.</summary>
    /// <param name="items">The items.</param>
    /// <returns><c>true</c> if somebody does.</returns>
    public static bool HasFullAncientSet(IReadOnlyCollection<Item> items)
    {
        var pieces = items.SelectMany(x => x.ItemSetGroups).Where(x => x.AncientSetDiscriminator != 0).ToHashSet();
        return pieces.Select(x => x.ItemSetGroup).OfType<ItemSetGroup>().Distinct().Any(x => x.Items.All(pieces.Contains));
    }
}
