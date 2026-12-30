// <copyright file="FenrirUpgrade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>What the two recipes for a better Fenrir have in common.</summary>
/// <remarks>
/// A Fenrir may only carry one color option (Black, Blue, or Gold); upgrading a horn that already has one is refused.
/// Unconfirmed: that a Talisman of Luck doesn't help here, and that shields count as armor.
/// </remarks>
internal static class FenrirUpgrade
{
    /// <summary>The price.</summary>
    public const int Price = 10_000_000;

    private const int JewelsOfLife = 5;

    /// <summary>Finds the items. The horn comes first, and the weapons or armor last.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isGoodEnough">Checks a weapon or a part of the armor.</param>
    /// <param name="links">The items.</param>
    /// <param name="successRate">The chance in percent.</param>
    /// <returns>Why the items don't fit; <c>null</c> if they do.</returns>
    public static CraftingResult? TryGetItems(Player player, Func<ItemFacts, bool> isGoodEnough, out IList<CraftingRequiredItemLink> links, out byte successRate)
    {
        links = [];
        successRate = 0;
        var rest = player.TemporaryStorage?.Items.ToList() ?? [];
        var (horns, chaos, life) = (Take(CraftingKinds.HornOfFenrir), Take(CraftingKinds.JewelOfChaos), Take(CraftingKinds.JewelOfLife));
        if (rest.Exists(x => !x.IsWearable() || !(x.Definition!.IsWeapon() || x.Definition!.IsArmor()) || !isGoodEnough(new(x, player.GameContext.ItemStatSettings))))
        {
            return CraftingResult.IncorrectMixItems;
        }

        var amounts = (Horns: horns.Count, Chaos: BaseItemCraftingHandler.CountPieces(chaos), Life: BaseItemCraftingHandler.CountPieces(life));
        if (amounts.Horns < 1 || amounts.Chaos < 1 || amounts.Life < JewelsOfLife || rest.Count == 0)
        {
            return CraftingResult.LackingMixItems;
        }

        if (horns.Count > 1 || chaos.Count > 1)
        {
            return CraftingResult.TooManyItems;
        }

        if (HasColorOption(horns[0]))
        {
            return CraftingResult.IncorrectMixItems;
        }

        var price = 0L;
        foreach (var item in rest)
        {
            if (player.GameContext.ItemPrices.GetSellingPrice(item) is not { } itemPrice)
            {
                return CraftingResult.IncorrectMixItems;
            }

            price += itemPrice;
        }

        successRate = (byte)Math.Max(0, MixRates.GetFenrirUpgrade(price));
        links =
        [
            new(horns, new TransientItemCraftingRequiredItem { SuccessResult = MixResult.StaysAsIs }),
            new(chaos, new ItemCraftingRequiredItem { MinimumAmount = 1, MaximumAmount = 1, SuccessResult = MixResult.Disappear, FailResult = MixResult.Disappear }),
            new(life, new ItemCraftingRequiredItem { MinimumAmount = JewelsOfLife, MaximumAmount = JewelsOfLife, SuccessResult = MixResult.Disappear, FailResult = MixResult.Disappear }),
            new(rest, new TransientItemCraftingRequiredItem()),
        ];
        return null;

        List<Item> Take((byte Group, short Number) kind)
        {
            var result = rest.FindAll(x => x.IsOfKind(kind));
            rest.RemoveAll(result.Contains);
            return result;
        }
    }

    /// <summary>Gets the horn.</summary>
    /// <param name="links">The items.</param>
    /// <returns>The horn.</returns>
    public static Item GetHorn(IList<CraftingRequiredItemLink> links) => links[0].Items.First();

    /// <summary>Gets the weapons or armor.</summary>
    /// <param name="links">The items.</param>
    /// <returns>The weapons or armor.</returns>
    public static IEnumerable<Item> GetMaterial(IList<CraftingRequiredItemLink> links) => links[^1].Items;

    private static bool HasColorOption(Item horn)
        => horn.ItemOptions.Any(x => x.ItemOption?.OptionType == ItemOptionTypes.BlackFenrir
            || x.ItemOption?.OptionType == ItemOptionTypes.BlueFenrir
            || x.ItemOption?.OptionType == ItemOptionTypes.GoldFenrir);
}
