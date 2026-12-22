// <copyright file="InvasionEndedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>An invasion ended.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="InvasionName">The name of the invasion.</param>
public sealed record InvasionEndedEvent(byte ServerId, DateTime TimestampUtc, string InvasionName) : GameEvent(ServerId, TimestampUtc);
