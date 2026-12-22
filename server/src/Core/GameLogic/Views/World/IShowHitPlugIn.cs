// <copyright file="IShowHitPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows the damage of a hit.
/// </summary>
public interface IShowHitPlugIn : IViewPlugIn
{
    /// <summary>Shows a hit.</summary>
    /// <param name="target">Who was hit.</param>
    /// <param name="hitInfo">The damage; 0 for a miss.</param>
    /// <returns>The task.</returns>
    ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo);
}
