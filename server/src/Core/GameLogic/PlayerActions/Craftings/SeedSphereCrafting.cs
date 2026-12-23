// <copyright file="SeedSphereCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Makes a seed sphere of a seed and a sphere. Its level is the one of the seed.</summary>
/// <param name="settings">The settings.</param>
public class SeedSphereCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    private const byte SeedSphereGroup = 12;

    /// <summary>Gets the reference of the sphere in the recipe.</summary>
    public static byte SphereReference { get; } = 0x66;

    /// <summary>Gets the reference of the seed in the recipe.</summary>
    public static byte SeedReference { get; } = 0x77;

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
        => FindResult(player, requiredItems) is null ? CraftingResult.IncorrectMixItems : null;

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
        => new([CreateItem(player, FindResult(player, requiredItems)!, CraftingKinds.GetReferenced(requiredItems, SeedReference)!.Level)]);

    private static ItemDefinition? FindResult(Player player, IList<CraftingRequiredItemLink> requiredItems)
        => CraftingKinds.GetReferenced(requiredItems, SeedReference)?.Definition is { Group: SeedSphereGroup, Number: >= 60 and <= 65 and var seed }
            && CraftingKinds.GetReferenced(requiredItems, SphereReference)?.Definition is { Group: SeedSphereGroup, Number: >= 70 and <= 74 and var sphere }
            ? CraftingKinds.FindDefinition(player, (SeedSphereGroup, (short)SocketRules.GetSeedSphereNumber(seed, sphere)))
            : null;
}
