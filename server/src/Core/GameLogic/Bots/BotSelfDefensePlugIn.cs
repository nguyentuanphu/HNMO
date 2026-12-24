// <copyright file="BotSelfDefensePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Lets bots strike back at players who attack them.</summary>
[Guid("7E2B9C41-5A8D-4F36-B190-3D6E84C7F215")]
[PlugIn]
public class BotSelfDefensePlugIn : IAttackableGotHitPlugIn
{
    /// <inheritdoc />
    public ValueTask AttackableGotHitAsync(IAttackable attackable, ICombatant attacker, HitInfo hitInfo)
    {
        if (attackable is BotPlayer bot && (attacker as Player ?? attacker.Owner as Player) is { } player && player != bot)
        {
            bot.SetOpponent(player);
        }

        return default;
    }
}
