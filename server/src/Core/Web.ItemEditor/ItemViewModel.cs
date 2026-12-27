// <copyright file="ItemViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>View model for rendering an <see cref="Item"/> inside the item-grid editor (§3.6).</summary>
public sealed class ItemViewModel
{
    private static readonly int[] LevelMapping = [0, 0, 0, 3, 3, 5, 5, 7, 7, 9, 9, 11, 11, 13, 13, 15, 15];

    /// <summary>Initializes a new instance of the <see cref="ItemViewModel"/> class.</summary>
    /// <param name="item">The underlying item.</param>
    public ItemViewModel(Item item)
    {
        this.Item = item ?? throw new ArgumentNullException(nameof(item));
    }

    /// <summary>Gets the underlying item.</summary>
    public Item Item { get; }

    /// <summary>Gets the resolved relative icon path (§3.6).</summary>
    public string IconPath => GetIconPath(this.Item);

    /// <summary>Computes the relative icon path for <paramref name="item"/>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The relative URL path.</returns>
    public static string GetIconPath(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var def = item.Definition;
        if (def is null)
        {
            return "item-icons/items/item_0_0_0.png";
        }

        var effectLevel = GetEffectLevel(item, def);
        var suffix = GetOptionSuffix(item, def);
        return $"item-icons/items/item_{def.Group}_{def.Number}_{effectLevel}{suffix}.png";
    }

    private static int GetEffectLevel(Item item, ItemDefinition def)
    {
        if (def.IsWing() || (def.Group == 13 && def.Number is 4 or 5 or 37))
        {
            return 0;
        }

        if (!item.IsWearable())
        {
            return item.Level;
        }

        return LevelMapping[Math.Clamp((int)item.Level, 0, 16)];
    }

    private static string GetOptionSuffix(Item item, ItemDefinition def)
    {
        if (item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.AncientBonus
                                      || o.ItemOption?.OptionType == ItemOptionTypes.AncientOption))
        {
            return "_a";
        }

        if (def.Group < 12 && item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent))
        {
            return "_e";
        }

        return string.Empty;
    }
}
