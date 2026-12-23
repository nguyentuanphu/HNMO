// <copyright file="IChangeTerrainAttributesViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Changes the ground of the map during a game.</summary>
public interface IChangeTerrainAttributesViewPlugin : IViewPlugIn
{
    /// <summary>Changes an attribute in areas of the map.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="setAttribute">Whether the areas get it, or lose it.</param>
    /// <param name="areas">The areas.</param>
    /// <returns>The task.</returns>
    ValueTask ChangeAttributesAsync(TerrainAttributeType attribute, bool setAttribute, IReadOnlyCollection<(byte StartX, byte StartY, byte EndX, byte EndY)> areas);
}
