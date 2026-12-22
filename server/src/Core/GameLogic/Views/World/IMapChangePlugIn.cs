// <copyright file="IMapChangePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows changes of the map.
/// </summary>
public interface IMapChangePlugIn : IViewPlugIn
{
    /// <summary>Shows the current map and position.</summary>
    /// <returns>The task.</returns>
    ValueTask MapChangeAsync();

    /// <summary>Shows that the character stays where it is.</summary>
    /// <returns>The task.</returns>
    ValueTask MapChangeFailedAsync();
}
