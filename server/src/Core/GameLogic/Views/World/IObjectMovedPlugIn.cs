// <copyright file="IObjectMovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows that an object moves.
/// </summary>
public interface IObjectMovedPlugIn : IViewPlugIn
{
    /// <summary>Shows the move.</summary>
    /// <param name="movedObject">The object.</param>
    /// <param name="moveType">How it moves.</param>
    /// <returns>The task.</returns>
    ValueTask ObjectMovedAsync(ILocateable movedObject, MoveType moveType);
}
