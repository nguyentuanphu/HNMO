// <copyright file="IShowAnimationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.DataModel.Configuration;

/// <summary>
/// Shows movements of objects, like an attack.
/// </summary>
public interface IShowAnimationPlugIn : IViewPlugIn
{
    /// <summary>Shows an animation.</summary>
    /// <param name="animatingObj">The object which moves.</param>
    /// <param name="animation">The number of the animation.</param>
    /// <param name="targetObj">The target, if there is one.</param>
    /// <param name="direction">The direction in which the object looks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowAnimationAsync(IIdentifiable animatingObj, byte animation, IIdentifiable? targetObj, Direction direction);

    /// <summary>Shows the attack of a monster.</summary>
    /// <param name="animatingObj">The object which moves.</param>
    /// <param name="targetObj">The target, if there is one.</param>
    /// <param name="direction">The direction in which the object looks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMonsterAttackAnimationAsync(IIdentifiable animatingObj, IIdentifiable? targetObj, Direction direction);
}
