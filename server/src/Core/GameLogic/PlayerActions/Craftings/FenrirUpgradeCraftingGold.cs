// <copyright file="FenrirUpgradeCraftingGold.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Makes a gold Fenrir with the help of excellent weapons or armor.</summary>
/// <remarks>Unconfirmed: that weapons and armor may be mixed here.</remarks>
public class FenrirUpgradeCraftingGold : BaseItemCraftingHandler
{
    /// <inheritdoc />
    public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
        => FenrirUpgrade.TryGetItems(player, x => x is { Level: >= 11, OptionLevel: >= 1, IsExcellent: true }, out items, out successRateByItems)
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

    private static List<IncreasableItemOption> GetOptions(IList<CraftingRequiredItemLink> items) => GetPossibleOptions(FenrirUpgrade.GetHorn(items), ItemOptionTypes.GoldFenrir);
}
