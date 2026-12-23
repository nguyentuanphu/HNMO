// <copyright file="NpcBuffRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.GameLogic.Attributes;

/// <summary>Asks an NPC for its effects.</summary>
public class NpcBuffRequestAction
{
    /// <summary>Gives the player the effects of the NPC with whom it talks.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: a player with a wrong level isn't told why it gets nothing.</remarks>
    public async ValueTask RequestBuffAsync(Player player)
    {
        if (!player.IsAlive
            || player.PlayerState.CurrentState != PlayerState.NpcDialogOpened
            || player.OpenedNpc is not { } npc
            || await player.GameContext.QuestRules.TryGiveEffectsAsync(player, npc).ConfigureAwait(false))
        {
            return;
        }

        var level = player.Attributes?[Stats.Level] ?? 0;
        foreach (var buff in npc.Definition.Buffs.Where(x => !(level < x.MinimumLevel) && !(level > x.MaximumLevel)))
        {
            if (buff.MagicEffectDefinition is { } definition && player.CreateOwnEffect(definition) is { } effect)
            {
                await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
            }
        }
    }
}
