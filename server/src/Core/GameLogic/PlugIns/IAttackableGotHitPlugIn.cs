// <copyright file="IAttackableGotHitPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when somebody was hit.</summary>
[Guid("4FD59298-0424-4F93-83E5-290C8E7EB5E5")]
[PlugInPoint("Attackable got hit", "Is called when a player was hit.")]
public interface IAttackableGotHitPlugIn
{
    /// <summary>Is called after a hit, also after a miss.</summary>
    /// <param name="attackable">Who was hit.</param>
    /// <param name="attacker">Who caused it.</param>
    /// <param name="hitInfo">The damage.</param>
    /// <returns>The task.</returns>
    ValueTask AttackableGotHitAsync(IAttackable attackable, ICombatant attacker, HitInfo hitInfo);
}
