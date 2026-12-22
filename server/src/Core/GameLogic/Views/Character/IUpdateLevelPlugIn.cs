// <copyright file="IUpdateLevelPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the levels of the character.
/// </summary>
public interface IUpdateLevelPlugIn : IViewPlugIn
{
    /// <summary>Shows the current level.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateLevelAsync();

    /// <summary>Shows the current master level.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateMasterLevelAsync();
}
