// <copyright file="IUpdateCharacterBaseStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the base stats of the character.
/// </summary>
public interface IUpdateCharacterBaseStatsPlugIn : IViewPlugIn
{
    /// <summary>Shows the current base stats.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateCharacterBaseStatsAsync();
}
