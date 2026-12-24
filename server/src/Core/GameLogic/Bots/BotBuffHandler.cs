// <copyright file="BotBuffHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Quests;

/// <summary>Lets bots get the help which the Elf Soldier gives to lower levels.</summary>
public sealed class BotBuffHandler : IBotErrand
{
    private static readonly TalkNpcAction Talk = new();
    private static readonly CloseNpcDialogAction Close = new();
    private static readonly NpcBuffRequestAction Request = new();

    /// <inheritdoc />
    /// <remarks>Whether something is missing depends on the NPC.</remarks>
    public bool IsNeeded(BotPlayer bot) => true;

    /// <inheritdoc />
    public int GetUse(BotPlayer bot, MonsterDefinition npc)
    {
        var level = bot.Attributes?[Stats.Level] ?? 0;
        return npc.Buffs.Count(x => !(level < x.MinimumLevel)
            && !(level > x.MaximumLevel)
            && x.MagicEffectDefinition is { } effect
            && !bot.MagicEffectList.HasEffect(effect.Number));
    }

    /// <inheritdoc />
    public async ValueTask PerformAsync(BotPlayer bot, NonPlayerCharacter npc)
    {
        await Talk.TalkToNpcAsync(bot, npc).ConfigureAwait(false);
        if (bot.OpenedNpc == npc)
        {
            try
            {
                await Request.RequestBuffAsync(bot).ConfigureAwait(false);
            }
            finally
            {
                await Close.CloseNpcDialogAsync(bot).ConfigureAwait(false);
            }
        }
    }
}
