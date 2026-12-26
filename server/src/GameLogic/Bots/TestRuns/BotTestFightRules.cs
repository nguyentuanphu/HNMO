// <copyright file="BotTestFightRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Lets the two bots of a <see cref="BotTestFight"/> hit each other without becoming outlaws, and counts what they do. It is only
/// known to the world of its run.
/// </summary>
[Guid("B0E1B5A9-6D0F-4C0B-8C55-0D5D3F4B7E16")]
internal sealed class BotTestFightRules : IAttackableGotHitPlugIn, IPlayerKillPenaltyExemptionPlugIn
{
    /// <inheritdoc />
    public void AttackableGotHit(IAttackable attackable, IAttacker attacker, HitInfo hitInfo)
    {
        if ((attacker as Player ?? (attacker as IPlayerSurrogate)?.Owner) is BotPlayer { Fight: { } fight } bot
            && attackable is BotPlayer struck
            && ReferenceEquals(struck.Fight, fight))
        {
            fight.AddDamage(bot, (long)hitInfo.HealthDamage + hitInfo.ShieldDamage);
        }
    }

    /// <inheritdoc />
    public void CheckExemption(Player attacker, Player defender, PlayerKillPenaltyExemptionArgs eventArgs)
    {
        // The loser counts as dead a moment before the kill is judged, and the fight can be over by then.
        if (attacker is BotPlayer { LastFight: { } fight } && defender is BotPlayer rival && ReferenceEquals(rival.LastFight, fight))
        {
            eventArgs.IsExempted = true;
        }
    }
}
