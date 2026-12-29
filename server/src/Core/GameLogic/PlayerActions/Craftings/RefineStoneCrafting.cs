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
/// <remarks>
/// Missing: some items don't count up to level 3, but no spec names them. Unconfirmed: lower stones have the same conditions, and it's a
/// success even if no stone came out.
/// </remarks>
public class RefineStoneCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings)
{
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

        // Basic starter items (first two indices in weapon/shield groups or explicit low drop level 1..19)
        // cannot produce Lower Refine Stones below +4.
        return (definition.Group <= 6 && definition.Number <= 1)
            || (definition.DropLevel is > 0 and < 20);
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
