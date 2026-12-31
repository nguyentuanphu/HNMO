// <copyright file="ActiveCrossSeasonSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Represents an active online session registered for an account in a specific season and server node.</summary>
/// <param name="LoginName">The account login name.</param>
/// <param name="Season">The season/realm identifier holding the session.</param>
/// <param name="ServerId">The game server identifier within the season.</param>
/// <param name="UpdatedUtc">The UTC timestamp when the session was recorded.</param>
public sealed record ActiveCrossSeasonSession(string LoginName, string Season, int ServerId, DateTime UpdatedUtc);
