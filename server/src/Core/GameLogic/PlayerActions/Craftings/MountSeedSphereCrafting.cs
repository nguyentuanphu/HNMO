// <copyright file="MountSeedSphereCrafting.cs" company="HNMO">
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

/// <summary>Puts a seed sphere into an empty socket. Three in the right order can give a bonus.</summary>
/// <param name="settings">The settings.</param>
public class MountSeedSphereCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>Gets the reference of the seed sphere in the recipe.</summary>
    public static byte SeedSphereReference { get; } = 0x77;

    /// <summary>Gets the reference of the item with the sockets in the recipe.</summary>
    public static byte SocketItemReference { get; } = 0x88;

    /// <inheritdoc />
    protected override bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requirement)
        => base.RequiredItemMatches(item, requirement) && (requirement.Reference != SocketItemReference || item.SocketCount > 0);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: a seed sphere which the item can't have is refused.</remarks>
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
        => CraftingKinds.GetReferenced(requiredItems, SocketItemReference) is { } item && FindOption(item, requiredItems) is not null && socketSlot < item.SocketCount && ItemSockets.Find(item, socketSlot) is null
            ? null
            : CraftingResult.IncorrectMixItems;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: which bonus belongs to which order. The first one, by its number, is taken for the first order.</remarks>
    protected override async ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var item = CraftingKinds.GetReferenced(requiredItems, SocketItemReference)!;
        var (option, level) = FindOption(item, requiredItems)!.Value;
        AddOption(player, item, option, level).Index = socketSlot;
        var (isWeapon, elements) = (item.Definition!.IsWeapon(), ItemSockets.GetElements(item));
        var bonuses = GetPossibleOptions(item, ItemOptionTypes.SocketBonusOption).OrderBy(x => x.Number).ToList();
        if (SocketRules.RollBonus(isWeapon, elements, socketSlot, player.Random)
            && (bonuses.ElementAtOrDefault(SocketRules.GetBonusCombination(isWeapon, elements)) ?? bonuses.LastOrDefault()) is { } bonus)
        {
            await RemoveOptionsAsync(player, item, ItemOptionTypes.SocketBonusOption).ConfigureAwait(false);
            AddOption(player, item, bonus);
        }

        return [item];
    }

    private static (IncreasableItemOption Option, int Level)? FindOption(Item item, IList<CraftingRequiredItemLink> requiredItems)
        => CraftingKinds.GetReferenced(requiredItems, SeedSphereReference) is { } seedSphere ? ItemSockets.FindOption(GetPossibleOptions(item, ItemOptionTypes.SocketOption), seedSphere) : null;
}
