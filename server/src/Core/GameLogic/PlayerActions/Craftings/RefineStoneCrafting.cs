// <copyright file="RefineStoneCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Makes refine stones of worn out items. Each item has its own chance.</summary>
/// <param name="settings">The settings.</param>
/// <remarks>Unconfirmed: lower stones have the same conditions, and it's a success even if no stone came out.</remarks>
public class RefineStoneCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
    /// <summary>
    /// Fixed list of 84 basic/starter wearable items that cannot produce Lower Refine Stones below +4.
    /// Includes Leather Armor (8,5), Short Sword (0,1), Rapier (0,2), and the full starter weapon, shield, and low-tier armor sets.
    /// </summary>
    internal static readonly HashSet<(byte Group, short Number)> WeakItemsBelowPlusFour =
    [

        // Starter weapons (Group 0: Swords, 1: Axes, 2: Maces, 3: Spears, 4: Bows/Crossbows, 5: Staves)
        (0, 0), (0, 1), (0, 2), (0, 4),
        (1, 0), (1, 1), (1, 2),
        (2, 0), (2, 1), (2, 2),
        (3, 1), (3, 2), (3, 3), (3, 5),
        (4, 0), (4, 1), (4, 2), (4, 3), (4, 8), (4, 9), (4, 10), (4, 11),
        (5, 0), (5, 1), (5, 2),

        // Starter shields (Group 6)
        (6, 0), (6, 1), (6, 2), (6, 3), (6, 4), (6, 6), (6, 7), (6, 9), (6, 10),

        // Bronze set (0)
        (7, 0), (8, 0), (9, 0), (10, 0), (11, 0),

        // Pad set (2)
        (7, 2), (8, 2), (9, 2), (10, 2), (11, 2),

        // Bone set (4)
        (7, 4), (8, 4), (9, 4), (10, 4), (11, 4),

        // Leather set (5) — includes Leather Armor (8, 5)
        (7, 5), (8, 5), (9, 5), (10, 5), (11, 5),

        // Scale set (6)
        (7, 6), (8, 6), (9, 6), (10, 6), (11, 6),

        // Sphinx set (7)
        (7, 7), (8, 7), (9, 7), (10, 7), (11, 7),

        // Brass set (8)
        (7, 8), (8, 8), (9, 8), (10, 8), (11, 8),

        // Vine set (10)
        (7, 10), (8, 10), (9, 10), (10, 10), (11, 10),

        // Silk set (11)
        (7, 11), (8, 11), (9, 11), (10, 11), (11, 11),

        // Wind set (12)
        (7, 12), (8, 12), (9, 12), (10, 12), (11, 12),
    ];

    /// <summary>Gets the reference of the items for lower refine stones in the recipe.</summary>
    public static byte LowerRefineStoneReference { get; } = 0x11;

    /// <summary>Gets the reference of the items for higher refine stones in the recipe.</summary>
    public static byte HigherRefineStoneReference { get; } = 0x22;

    private static (byte Group, short Number) LowerRefineStone => (14, 43);

    private static (byte Group, short Number) HigherRefineStone => (14, 44);

    /// <inheritdoc />
    protected override bool RequiredItemMatches(Item item, ItemCraftingRequiredItem requirement)
        => base.RequiredItemMatches(item, requirement)
            && ((requirement.Reference != LowerRefineStoneReference && requirement.Reference != HigherRefineStoneReference)
                || (item.IsWearable()
                    && item.ItemSetGroups.All(x => !x.ItemSetGroup.IsAncient())
                    && item.ItemOptions.All(x => x.ItemOption.GetKind() != ItemOptionKind.Harmony)
                    && HasValidMinimumWeaponDamage(item)
                    && (requirement.Reference != LowerRefineStoneReference || !IsSimpleWeakItemBelowPlusFour(item))));

    /// <inheritdoc />
    protected override CraftingResult? ValidateMix(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot)
        => CraftingKinds.FindDefinition(player, LowerRefineStone) is null || CraftingKinds.FindDefinition(player, HigherRefineStone) is null ? CraftingResult.IncorrectMixItems : null;

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var higher = HarmonyStones.RollHigherStones(CountItems(HigherRefineStoneReference), player.Random);
        var lower = HarmonyStones.RollLowerStones(CountItems(LowerRefineStoneReference), player.Random);
        return new([.. CreateStones(higher, HigherRefineStone), .. CreateStones(lower, LowerRefineStone)]);

        int CountItems(byte reference) => requiredItems.Where(x => x.ItemRequirement.Reference == reference).Sum(x => x.Items.Count());

        IEnumerable<Item> CreateStones(int count, (byte Group, short Number) kind) => Enumerable.Range(0, count).Select(_ => CreateItem(player, CraftingKinds.FindDefinition(player, kind)!, durability: 1));
    }

    private static bool IsSimpleWeakItemBelowPlusFour(Item item)
    {
        if (item.Level >= 4 || item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Excellent))
        {
            return false;
        }

        if (item.Definition is not { } definition)
        {
            return false;
        }

        return WeakItemsBelowPlusFour.Contains((definition.Group, definition.Number));
    }

    private static bool HasValidMinimumWeaponDamage(Item item)
    {
        if (item.Definition is not { } definition || !definition.IsWeapon())
        {
            return true;
        }

        return definition.BasePowerUpAttributes.Any(x =>
            (x.TargetAttribute == Stats.MinimumPhysBaseDmgByWeapon
             || x.TargetAttribute == Stats.MinPhysBaseDmgByRightWeapon
             || x.TargetAttribute == Stats.MinimumWizBaseDmg
             || x.TargetAttribute == Stats.MinimumCurseBaseDmg)
            && x.BaseValue > 0);
    }
}
