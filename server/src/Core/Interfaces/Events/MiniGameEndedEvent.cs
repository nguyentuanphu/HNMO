// <copyright file="MiniGameEndedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A mini game ended.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="MiniGameTypeName">The type of the mini game.</param>
/// <param name="WinnerName">The name of the winner, if there is one.</param>
public sealed record MiniGameEndedEvent(byte ServerId, DateTime TimestampUtc, string MiniGameTypeName, string? WinnerName) : GameEvent(ServerId, TimestampUtc);
