// <copyright file="CastleSiegeRegistrationSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>What the administration sees of a registered guild.</summary>
/// <param name="GuildId">The guild.</param>
/// <param name="GuildName">Its present name, or the one at the registration if it doesn't exist any more.</param>
/// <param name="Marks">The number of marks.</param>
/// <param name="RegistrationOrder">Its place in the order of the registration.</param>
/// <param name="IsGuildDeleted">Whether the guild doesn't exist any more.</param>
public sealed record CastleSiegeRegistrationSnapshot(Guid GuildId, string GuildName, int Marks, int RegistrationOrder, bool IsGuildDeleted = false);
