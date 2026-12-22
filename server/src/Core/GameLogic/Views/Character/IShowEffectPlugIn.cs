// <copyright file="IShowEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows effects at an object.
/// </summary>
public interface IShowEffectPlugIn : IViewPlugIn
{
    /// <summary>Shows an effect.</summary>
    /// <param name="target">The object.</param>
    /// <param name="effectType">The effect.</param>
    /// <returns>The task.</returns>
    ValueTask ShowEffectAsync(IIdentifiable target, EffectType effectType);
}
