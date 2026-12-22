// <copyright file="IUpdateCharacterStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the stats of the character.
/// </summary>
public interface IUpdateCharacterStatsPlugIn : IViewPlugIn
{
    /// <summary>Shows all current stats.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateCharacterStatsAsync();
}
