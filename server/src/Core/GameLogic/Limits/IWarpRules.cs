// <copyright file="IWarpRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Configuration;

/// <summary>Rules for all ways to another map, which come from HNMO itself.</summary>
public interface IWarpRules
{
    /// <summary>Gets why a player can't go to a map now.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    /// <returns>The text for the player; <c>null</c> if it can.</returns>
    string? GetRefusal(Player player, GameMapDefinition map);

    /// <summary>Determines whether the two families fight on a map. Warps to it cost outlaws less.</summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c>, if they do.</returns>
    bool IsBattleZone(GameMapDefinition map);
}
