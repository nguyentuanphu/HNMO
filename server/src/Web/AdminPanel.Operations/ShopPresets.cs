// <copyright file="ShopPresets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// The rules of the ready-made shops. A preset only changes the item level of weapons, shields and armor. Which items a
/// shop sells, their places, options, and everything else (potions, arrows, scrolls, jewels, wings) stay. The price
/// follows the item level by itself.
/// </summary>
public static class ShopPresets
{
    private const byte LastArmorGroup = 11;

    /// <summary>Gets the item level which a shop item has in a preset.</summary>
    /// <param name="item">The shop item.</param>
    /// <param name="preset">The preset.</param>
    /// <returns>The item level; <c>null</c>, when presets don't change this kind of item.</returns>
    public static byte? LevelOf(Item item, ShopPreset preset)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Definition is not { ItemSlot: not null, IsAmmunition: false, MaximumItemLevel: > 0, Group: <= LastArmorGroup } definition)
        {
            return null;
        }

        return Math.Min(definition.MaximumItemLevel, preset switch
        {
            ShopPreset.Original => (byte)0,
            ShopPreset.Starter => StarterLevelOf(definition),
            ShopPreset.Balanced => (byte)7,
            ShopPreset.Fun => (byte)9,
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
        });
    }

    /// <summary>Applies a preset to the unsaved draft of one shop, as one step which can be undone.</summary>
    /// <param name="draft">The draft.</param>
    /// <param name="preset">The preset.</param>
    /// <returns>The number of items which got another level.</returns>
    public static int Apply(ShopDraft draft, ShopPreset preset)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var changed = 0;
        foreach (var item in draft.Items)
        {
            if (LevelOf(item, preset) is { } level && level != item.Level)
            {
                item.Level = level;
                changed++;
            }
        }

        draft.Record();
        return changed;
    }

    // Every item level asks for more stat points: the first items get the fewest, so a new player can wear them soon.
    private static byte StarterLevelOf(ItemDefinition definition) => definition.DropLevel switch
    {
        < 20 => 3,
        < 40 => 4,
        _ => 5,
    };
}
