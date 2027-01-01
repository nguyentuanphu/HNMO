// <copyright file="LuckTalismans.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// The Talismans of Luck in the craftings which are defined in code: the event tickets and the Fenrir upgrade. The
/// clients accept them there, too (the charm options of Data\Local\mix.bmd).
/// </summary>
internal static class LuckTalismans
{
    /// <summary>The pieces which one crafting takes at most; each adds one percent.</summary>
    private const int MaximumPieces = 10;

    /// <summary>Determines whether an item is a Talisman of Luck.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it is one.</returns>
    internal static bool IsTalisman(Item item) =>
        item.Definition is { } definition
        && definition.Group == ItemConstants.TalismanOfLuck.Group
        && definition.Number == ItemConstants.TalismanOfLuck.Number;

    /// <summary>Adds the talismans to the ingredients, with as many pieces as the rate can use.</summary>
    /// <param name="itemLinks">The ingredients.</param>
    /// <param name="talismans">The talismans in the machine.</param>
    /// <param name="successRate">The success rate without them.</param>
    /// <param name="maximumRate">The highest success rate of the crafting.</param>
    /// <returns>The success rate with them.</returns>
    internal static byte Add(IList<CraftingRequiredItemLink> itemLinks, IReadOnlyCollection<Item> talismans, byte successRate, byte maximumRate)
    {
        if (talismans.Count == 0
            || (PlugIns.ClassicRules.Active && Classic.ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicStrictChaosMachineRates)))
        {
            return successRate;
        }

        var pieces = Math.Min(Math.Min(talismans.Sum(ItemCosts.PiecesOf), MaximumPieces), Math.Max(0, maximumRate - successRate));
        var requirement = new TransientItemCraftingRequiredItem
        {
            PossibleItems = { talismans.First().Definition! },
            MinimumAmount = 0,
            MaximumAmount = MaximumPieces,
            AddPercentage = 1,
        };
        itemLinks.Add(new CraftingRequiredItemLink(talismans, requirement) { Pieces = pieces });
        return (byte)(successRate + pieces);
    }
}
