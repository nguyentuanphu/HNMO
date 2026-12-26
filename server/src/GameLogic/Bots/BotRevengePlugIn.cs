// <copyright file="BotRevengePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Notes when a (human) player kills a server-side bot, so the bot can march back to the place of
/// its death after respawning and take revenge on the killer. A bot which shrugs off being killed
/// and calmly heads for the next hunting ground is an obvious bot giveaway - a real player comes
/// back angry. The return march happens in the <see cref="BotNavigator"/>; the counter-attack in
/// the offline <see cref="CombatHandler"/>, whose re-armed aggressor memory keeps the killer
/// prioritized - struck only once the game's own rules make it legal (see <see cref="BotPvpRules"/>).
/// A death by a monster is noted, too, so the bot avoids places where it dies again and again (see <see cref="BotCaution"/>).
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotRevengePlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotRevengePlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("29B871B0-FBCF-44D4-A677-8A9832AAC193")]
public class BotRevengePlugIn : IAttackableGotKilledPlugIn
{
    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is OfflinePlayer bot
            && bot.Account?.IsBot == true
            && bot.CurrentMiniGame is null // a death in an event (Chaos Castle) is part of the game, not a wrong to avenge
            && killer is Player killerPlayer
            && killerPlayer is not OfflinePlayer
            && !ReferenceEquals(killerPlayer, killed))
        {
            bot.RegisterDeathByPlayer(killerPlayer);
        }
        else if (killer is NPC.Monster { SummonedBy: null }
                 && killed is OfflinePlayer { CurrentMiniGame: null } victim
                 && BotFairnessRules.IsBot(victim))
        {
            BotHourReport.Of(victim.GameContext).AddDeath(victim.CurrentMap?.Definition);
            if (BotFeaturePlugIn.GetConfiguration(victim.GameContext) is not { CarefulFighting: false })
            {
                victim.RegisterDeathByMonster();
            }
        }
        else
        {
            // Nothing to learn from.
        }

        return ValueTask.CompletedTask;
    }
}
