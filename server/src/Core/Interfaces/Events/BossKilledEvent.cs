// <copyright file="BossKilledEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A boss was killed.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="KillerName">The name of the player who killed it.</param>
/// <param name="MonsterName">The name of the boss.</param>
/// <param name="MapName">The name of the map.</param>
public sealed record BossKilledEvent(byte ServerId, DateTime TimestampUtc, string KillerName, string MonsterName, string MapName) : GameEvent(ServerId, TimestampUtc);
