// <copyright file="AccountLoginBlockedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The login to an account was blocked.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="AccountId">The identifier of the account.</param>
/// <param name="LoginName">The login name.</param>
/// <param name="Reason">The reason.</param>
public sealed record AccountLoginBlockedEvent(byte ServerId, DateTime TimestampUtc, Guid AccountId, string LoginName, string Reason) : GameEvent(ServerId, TimestampUtc);
