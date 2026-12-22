// <copyright file="InvasionStartedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>An invasion started.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="InvasionName">The name of the invasion.</param>
/// <param name="MapName">The name of the map, if it is only one.</param>
public sealed record InvasionStartedEvent(byte ServerId, DateTime TimestampUtc, string InvasionName, string? MapName) : GameEvent(ServerId, TimestampUtc);
