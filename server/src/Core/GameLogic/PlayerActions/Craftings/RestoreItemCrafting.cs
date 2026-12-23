// <copyright file="RestoreItemCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Takes the option of a Jewel of Harmony off an item. The level of the option decides the price.</summary>
/// <param name="settings">The settings.</param>
public class RestoreItemCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
        => base.TryGetRequiredItems(player, out items, out successRateByItems) ?? (FindOption(items) is null ? CraftingResult.IncorrectMixItems : null);

    /// <inheritdoc />
    protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => HarmonyStones.GetRestorePrice(FindOption(requiredItems)!.Value.Option.Level);

    /// <inheritdoc />
    protected override async ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var item = FindOption(requiredItems)!.Value.Item;
        await RemoveOptionsAsync(player, item, ItemOptionTypes.HarmonyOption).ConfigureAwait(false);
        return [item];
    }

    private static (Item Item, ItemOptionLink Option)? FindOption(IList<CraftingRequiredItemLink> requiredItems)
    {
        foreach (var item in requiredItems.SelectMany(x => x.Items))
        {
            if (item.ItemOptions.FirstOrDefault(x => x.ItemOption.GetKind() == ItemOptionKind.Harmony) is { } option)
            {
                return (item, option);
            }
        }

        return null;
    }
}
