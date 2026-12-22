// <copyright file="IDeactivateMagicEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows that a magic effect ends.
/// </summary>
public interface IDeactivateMagicEffectPlugIn : IViewPlugIn
{
    /// <summary>Shows that an effect ends.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="affectedObject">Who has it.</param>
    /// <returns>The task.</returns>
    ValueTask DeactivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject);
}
