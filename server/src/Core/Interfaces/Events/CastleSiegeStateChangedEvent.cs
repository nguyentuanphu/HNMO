// <copyright file="CastleSiegeStateChangedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The castle siege has a new state.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="StateName">The name of the state.</param>
/// <param name="DefendingAllianceName">The name of the defending alliance, if there is one.</param>
public sealed record CastleSiegeStateChangedEvent(byte ServerId, DateTime TimestampUtc, string StateName, string? DefendingAllianceName) : GameEvent(ServerId, TimestampUtc);
