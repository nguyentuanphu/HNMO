// <copyright file="IActivateMagicEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows that a magic effect begins.
/// </summary>
public interface IActivateMagicEffectPlugIn : IViewPlugIn
{
    /// <summary>Shows that an effect begins.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="affectedObject">Who has it.</param>
    /// <returns>The task.</returns>
    ValueTask ActivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject);
}
