// <copyright file="AccountUnlinkedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>An account isn't linked to an external account anymore.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="AccountId">The identifier of the account.</param>
/// <param name="LoginName">The login name.</param>
/// <param name="ProviderName">The name of the provider of the external account.</param>
public sealed record AccountUnlinkedEvent(byte ServerId, DateTime TimestampUtc, Guid AccountId, string LoginName, string ProviderName) : GameEvent(ServerId, TimestampUtc);
