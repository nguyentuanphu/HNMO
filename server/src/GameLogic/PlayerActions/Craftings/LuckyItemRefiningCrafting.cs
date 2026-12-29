// <copyright file="LuckyItemRefiningCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Crafting which refines a lucky armor to one of the result items: the jewel of extension or the jewel of elevation.
/// </summary>
/// <remarks>
/// The success rate depends on the durability of the armor: with its full durability it is the
/// <see cref="SimpleCraftingSettings.MaximumSuccessPercent"/>, otherwise the <see cref="SimpleCraftingSettings.SuccessPercent"/>.
/// The armor is used up in any case. An armor without durability isn't accepted.
/// </remarks>
public class LuckyItemRefiningCrafting : SimpleItemCraftingHandler
{
    private readonly SimpleCraftingSettings _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="LuckyItemRefiningCrafting"/> class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public LuckyItemRefiningCrafting(SimpleCraftingSettings settings)
        : base(settings)
    {
        this._settings = settings;
    }

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRate)
    {
        if (base.TryGetRequiredItems(player, out items, out successRate) is { } error)
        {
            return error;
        }

        var armors = items.SelectMany(link => link.Items).ToList();
        if (armors.Count != 1 || armors[0].Durability <= 0)
        {
            return CraftingResult.IncorrectMixItems;
        }

        var isUnworn = armors[0].Durability >= armors[0].GetMaximumDurabilityOfOnePiece();
        successRate = Math.Min(isUnworn && this._settings.MaximumSuccessPercent > 0 ? this._settings.MaximumSuccessPercent : this._settings.SuccessPercent, (byte)100);
        return default;
    }
}
