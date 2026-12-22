// <copyright file="MiniGameStartedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A mini game started.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="MiniGameTypeName">The type of the mini game.</param>
/// <param name="PlayerCount">The number of players.</param>
public sealed record MiniGameStartedEvent(byte ServerId, DateTime TimestampUtc, string MiniGameTypeName, int PlayerCount) : GameEvent(ServerId, TimestampUtc);
