// <copyright file="FenrirUpgradeCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Makes a black Fenrir with the help of weapons, or a blue one with the help of armor.</summary>
/// <remarks>Unconfirmed: that excellent items are taken too.</remarks>
public class FenrirUpgradeCrafting : BaseItemCraftingHandler
{
    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
        => FenrirUpgrade.TryGetItems(player, x => x is { Level: >= 4, OptionLevel: >= 1 }, out items, out successRateByItems)
            ?? (GetOptions(items).Count == 0 ? CraftingResult.IncorrectMixItems : null);

    /// <inheritdoc />
    protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => FenrirUpgrade.Price;

    /// <inheritdoc />
    protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
    {
        var horn = FenrirUpgrade.GetHorn(requiredItems);
        GetOptions(requiredItems).ForEach(x => AddOption(player, horn, x));
        return new([horn]);
    }

    /// <summary>Gets the options for the horn.</summary>
    /// <returns>The options; none if there are both weapons and armor.</returns>
    private static List<IncreasableItemOption> GetOptions(IList<CraftingRequiredItemLink> items)
    {
        var material = FenrirUpgrade.GetMaterial(items).ToList();
        var horn = FenrirUpgrade.GetHorn(items);
        return material.TrueForAll(x => x.Definition!.IsWeapon()) ? GetPossibleOptions(horn, ItemOptionTypes.BlackFenrir)
            : material.TrueForAll(x => x.Definition!.IsArmor()) ? GetPossibleOptions(horn, ItemOptionTypes.BlueFenrir)
            : [];
    }
}
