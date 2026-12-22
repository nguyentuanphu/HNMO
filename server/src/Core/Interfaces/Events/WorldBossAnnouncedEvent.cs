// <copyright file="WorldBossAnnouncedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A world boss was announced.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="BossName">The name of the boss.</param>
/// <param name="MapName">The name of the map.</param>
/// <param name="SpawnX">The horizontal position.</param>
/// <param name="SpawnY">The vertical position.</param>
/// <param name="Spawned">If set to <c>true</c>, it is there already.</param>
/// <param name="SpawnAtUtc">The time at which it appears, if it is known.</param>
/// <remarks>HNMO has its own file for this event. This one stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record WorldBossAnnouncedEvent(byte ServerId, DateTime TimestampUtc, string BossName, string MapName, byte SpawnX, byte SpawnY, bool Spawned, DateTime? SpawnAtUtc) : GameEvent(ServerId, TimestampUtc);
