// <copyright file="MiniGameEntranceOpenedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The entrance of a mini game was opened.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="MiniGameTypeName">The type of the mini game.</param>
/// <param name="MinimumPlayerLevel">The lowest level of a player.</param>
/// <param name="MaximumPlayerLevel">The highest level of a player.</param>
/// <param name="OpenDuration">The time until the entrance is closed.</param>
public sealed record MiniGameEntranceOpenedEvent(byte ServerId, DateTime TimestampUtc, string MiniGameTypeName, int MinimumPlayerLevel, int MaximumPlayerLevel, TimeSpan OpenDuration) : GameEvent(ServerId, TimestampUtc);
