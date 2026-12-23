// <copyright file="ItemRegistrationAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items.ItemRegistration;

using HNMO.GameLogic.PlugIns.ItemRegistration;

/// <summary>Registers an item at the NPC with whom a player talks.</summary>
public class ItemRegistrationAction
{
    /// <summary>Registers one item.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if the NPC doesn't register items. Then the same request can mean something else.</returns>
    public async ValueTask<bool> RegisterAsync(Player player)
    {
        var isKnown = false;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.IsAlive && player.OpenedNpc is { } npc && Find(player, npc.Definition.Number) is var (strategy, rule))
            {
                isKnown = true;
                await strategy.RegisterAsync(player, rule).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        return isKnown;
    }

    /// <summary>Finds how an NPC registers items.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npcNumber">The number of the NPC.</param>
    /// <returns>The strategy and the rule; <c>null</c> if the NPC doesn't register items.</returns>
    internal static (IItemRegistrationStrategy Strategy, NpcItemRegistrationRule Rule)? Find(Player player, short npcNumber)
    {
        var plugIns = player.GameContext.PlugInManager;
        return new FeaturePlugInContainer(plugIns).GetPlugIn<ItemRegistrationFeaturePlugIn>()?.Configuration?.Rules.FirstOrDefault(x => x.NpcNumber == npcNumber) is { } rule
            && plugIns.GetStrategy<short, IItemRegistrationStrategy>(npcNumber) is { } strategy
            ? (strategy, rule)
            : null;
    }
}
