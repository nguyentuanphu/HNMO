// <copyright file="IHnmoPentagramViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// A view which HNMO has added to the game. This is a stand-in until the original file is moved here.
/// </summary>
public interface IHnmoPentagramViewPlugIn : IViewPlugIn
{
    /// <summary>Shows: pentagram.</summary>
    /// <param name="json">The content as JSON.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPentagramAsync(string json);

    /// <summary>Shows: elemental hit.</summary>
    /// <param name="targetId">The number of the hit object.</param>
    /// <param name="damage">The damage.</param>
    /// <param name="element">The number of the element.</param>
    /// <returns>The task.</returns>
    ValueTask ShowElementalHitAsync(ushort targetId, int damage, byte element);
}
