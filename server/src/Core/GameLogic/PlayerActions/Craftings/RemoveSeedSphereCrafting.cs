// <copyright file="RemoveSeedSphereCrafting.cs" company="HNMO">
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

/// <summary>Empties a socket. The seed sphere is destroyed, and a bonus which depends on it goes too.</summary>
/// <param name="settings">The settings.</param>
public class RemoveSeedSphereCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>Gets the reference of the item with the sockets in the recipe.</summary>
    public static byte SocketItemReference { get; } = 0x88;

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
        => CraftingKinds.GetReferenced(requiredItems, SocketItemReference) is { } item && socketSlot < item.SocketCount && ItemSockets.Find(item, socketSlot) is not null ? null : CraftingResult.IncorrectMixItems;

    /// <inheritdoc />
    protected override async ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var item = CraftingKinds.GetReferenced(requiredItems, SocketItemReference)!;
        await RemoveOptionAsync(player, item, ItemSockets.Find(item, socketSlot)!).ConfigureAwait(false);
        if (!SocketRules.HasBonusCombination(item.Definition!.IsWeapon(), ItemSockets.GetElements(item)))
        {
            await RemoveOptionsAsync(player, item, ItemOptionTypes.SocketBonusOption).ConfigureAwait(false);
        }

        return [item];
    }
}
