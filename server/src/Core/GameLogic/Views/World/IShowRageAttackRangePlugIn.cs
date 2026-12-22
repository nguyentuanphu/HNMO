// <copyright file="IShowRageAttackRangePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows the targets of an attack of the rage fighter.
/// </summary>
public interface IShowRageAttackRangePlugIn : IViewPlugIn
{
    /// <summary>Shows the targets in range.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="targets">The targets.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRageAttackRangeAsync(ushort skillId, IEnumerable<IIdentifiable> targets);
}
