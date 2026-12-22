// <copyright file="INewNpcsInScopePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.GameLogic.NPC;

/// <summary>
/// Shows characters who come into view and aren't players.
/// </summary>
public interface INewNpcsInScopePlugIn : IViewPlugIn
{
    /// <summary>Shows the characters.</summary>
    /// <param name="newObjects">The characters.</param>
    /// <param name="isSpawned">If set to <c>true</c>, they appear on the map just now.</param>
    /// <returns>The task.</returns>
    ValueTask NewNpcsInScopeAsync(IEnumerable<NonPlayerCharacter> newObjects, bool isSpawned = true);
}
