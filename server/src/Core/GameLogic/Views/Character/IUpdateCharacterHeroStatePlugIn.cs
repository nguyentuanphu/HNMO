// <copyright file="IUpdateCharacterHeroStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>Tells the client that a player became or is no longer a hero or an outlaw.</summary>
public interface IUpdateCharacterHeroStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the current state of a player.</summary>
    /// <param name="affectedPlayer">The player.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateCharacterHeroStateAsync(Player affectedPlayer);
}
