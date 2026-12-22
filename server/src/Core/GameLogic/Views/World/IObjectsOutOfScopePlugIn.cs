// <copyright file="IObjectsOutOfScopePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows that objects are out of sight.
/// </summary>
public interface IObjectsOutOfScopePlugIn : IViewPlugIn
{
    /// <summary>Removes the objects from the view.</summary>
    /// <param name="objects">The objects.</param>
    /// <returns>The task.</returns>
    ValueTask ObjectsOutOfScopeAsync(IEnumerable<IIdentifiable> objects);
}
