// <copyright file="MiniGameMapKey.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Tells the running mini games apart.</summary>
/// <param name="MapNumber">The number of the map at which the players arrive.</param>
/// <param name="MiniGameLevel">The level.</param>
/// <param name="Owner">Whose own game it is; empty if it's for everybody.</param>
public record MiniGameMapKey(short MapNumber, byte MiniGameLevel, string Owner)
{
    /// <summary>Makes the key of the game which a player would enter.</summary>
    /// <param name="definition">The mini game.</param>
    /// <param name="requester">The player. Without one there is only a key if the game is for everybody.</param>
    /// <returns>The key; <c>null</c> if there is none.</returns>
    public static MiniGameMapKey? Create(MiniGameDefinition definition, Player? requester)
    {
        var owner = definition.MapCreationPolicy switch
        {
            MiniGameMapCreationPolicy.Shared => string.Empty,
            MiniGameMapCreationPolicy.OnePerParty => requester?.Party?.PartyMaster?.Name ?? requester?.Name,
            _ => requester?.Name,
        };
        return owner is not null && definition.Entrance?.Map is { } map ? new(map.Number, definition.GameLevel, owner) : null;
    }
}
