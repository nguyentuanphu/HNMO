// <copyright file="GuardianOptionCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Adds the options against other players to an item for level 380.</summary>
/// <param name="settings">The settings.</param>
public class GuardianOptionCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>Gets the reference of the item in the recipe.</summary>
    public static byte ItemReference { get; } = 0x88;

    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
    {
        var error = base.TryGetRequiredItems(player, out items, out successRateByItems);
        if (error is null && items.Where(x => x.ItemRequirement.Reference == ItemReference).Sum(x => CountPieces(x.Items)) > 1)
        {
            successRateByItems = 0;
            return CraftingResult.TooManyItems;
        }

        return error;
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: that an item is one for level 380 if it can have the option.</remarks>
    protected override bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requirement)
        => base.RequiredItemMatches(item, requirement)
            && (requirement.Reference != ItemReference
                || (item.Level >= 4
                    && item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Option && x.Level >= 1)
                    && item.ItemOptions.All(x => x.ItemOption.GetKind() != ItemOptionKind.Guardian)
                    && GetPossibleOptions(item, ItemOptionTypes.GuardianOption).Count > 0));

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        if (CraftingKinds.GetReferenced(requiredItems, ItemReference) is not { } item)
        {
            return new([]);
        }

        GetPossibleOptions(item, ItemOptionTypes.GuardianOption).ForEach(x => AddOption(player, item, x));
        return new([item]);
    }
}
