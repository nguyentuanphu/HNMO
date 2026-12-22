// <copyright file="MonsterItemDroppedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A monster dropped an item.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="ItemName">The name of the item.</param>
/// <param name="MonsterName">The name of the monster.</param>
/// <param name="MapName">The name of the map.</param>
/// <param name="KillerName">The name of the player who killed it, if there is one.</param>
public sealed record MonsterItemDroppedEvent(byte ServerId, DateTime TimestampUtc, string ItemName, string MonsterName, string MapName, string? KillerName) : GameEvent(ServerId, TimestampUtc);
