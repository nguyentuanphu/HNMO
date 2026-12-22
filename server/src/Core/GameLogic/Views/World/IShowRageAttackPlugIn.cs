// <copyright file="IShowRageAttackPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows attacks of the rage fighter.
/// </summary>
public interface IShowRageAttackPlugIn : IViewPlugIn
{
    /// <summary>Shows an attack.</summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target, if there is one.</param>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns>The task.</returns>
    ValueTask ShowAttackAsync(IIdentifiable attacker, IIdentifiable? target, ushort skillId);
}
