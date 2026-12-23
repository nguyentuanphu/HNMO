// <copyright file="IPartyMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>A place in a <see cref="Party"/>: a player, or what is left of one who has disconnected.</summary>
public interface IPartyMember
{
    /// <summary>Gets the number on the map.</summary>
    ushort Id { get; }

    /// <summary>Gets the name of the character.</summary>
    string Name { get; }

    /// <summary>Gets a value indicating whether the player is in the game.</summary>
    bool IsConnected { get; }

    /// <summary>Gets the map, or <c>null</c> while it isn't on any.</summary>
    GameMap? CurrentMap { get; }

    /// <summary>Gets the place on the map.</summary>
    Pathfinding.Point Position { get; }

    /// <summary>Gets the current health.</summary>
    uint CurrentHealth { get; }

    /// <summary>Gets the highest possible health.</summary>
    uint MaximumHealth { get; }

    /// <summary>Gets the current mana.</summary>
    uint CurrentMana { get; }

    /// <summary>Gets the highest possible mana.</summary>
    uint MaximumMana { get; }
}
