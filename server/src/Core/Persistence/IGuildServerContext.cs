// <copyright file="IGuildServerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Entities;

/// <summary>A context for the guilds.</summary>
/// <remarks>
/// The parameters and results of the first methods are the ones which the guild server uses.
/// Unconfirmed: the ones from <see cref="GetGuildMasterNamesAsync"/> on, except <see cref="GetAlliancesAsync"/>. The spec has only their names.
/// </remarks>
public interface IGuildServerContext : IContext
{
    /// <summary>Determines whether there is a guild with a name, in upper or lower case.</summary>
    /// <param name="guildName">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if there is one.</returns>
    ValueTask<bool> GuildWithNameExistsAsync(string guildName, CancellationToken cancellationToken = default);

    /// <summary>Gets the identifier of a guild. The exact name comes before one in other letters.</summary>
    /// <param name="guildName">The name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifier, if there is such a guild.</returns>
    ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName, CancellationToken cancellationToken = default);

    /// <summary>Gets the names of guilds.</summary>
    /// <param name="guildIds">The identifiers of the guilds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names of the guilds which exist.</returns>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default);

    /// <summary>Gets the names of the members of a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names by the identifiers of the characters.</returns>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(Guid guildId, CancellationToken cancellationToken = default);

    /// <summary>Gets the names of the masters of guilds.</summary>
    /// <param name="guildIds">The identifiers of the guilds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The names by the identifiers of the guilds.</returns>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetGuildMasterNamesAsync(IReadOnlyCollection<Guid> guildIds, CancellationToken cancellationToken = default);

    /// <summary>Gets the guild of a character and the position in it.</summary>
    /// <param name="characterName">The exact name of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The membership, if there is one.</returns>
    ValueTask<GuildMembership?> GetGuildMembershipAsync(string characterName, CancellationToken cancellationToken = default);

    /// <summary>Gets the guilds of an alliance.</summary>
    /// <param name="allianceMasterId">The identifier of the leading guild.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The guilds, also the leading one if it refers to itself.</returns>
    ValueTask<IEnumerable<Guild>> GetAlliancesAsync(Guid allianceMasterId, CancellationToken cancellationToken = default);

    /// <summary>Gets a part of all guilds, ordered by their names.</summary>
    /// <param name="skip">The number of guilds before the part.</param>
    /// <param name="count">The number of guilds in the part.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The guilds.</returns>
    ValueTask<IEnumerable<Guild>> GetGuildsOrderedByNameAsync(int skip, int count, CancellationToken cancellationToken = default);

    /// <summary>Gets a part of the guilds whose name contains a text, ordered by their names.</summary>
    /// <param name="text">The text.</param>
    /// <param name="skip">The number of guilds before the part.</param>
    /// <param name="count">The number of guilds in the part.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The guilds.</returns>
    ValueTask<IEnumerable<Guild>> SearchGuildsAsync(string text, int skip, int count, CancellationToken cancellationToken = default);

    /// <summary>Gets the leading guilds of all alliances.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The identifiers.</returns>
    ValueTask<IReadOnlyCollection<Guid>> GetAllianceMasterIdsAsync(CancellationToken cancellationToken = default);

    /// <summary>Counts the guilds whose name contains a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of guilds.</returns>
    ValueTask<int> CountGuildsAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Counts the guilds and alliances.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The numbers.</returns>
    ValueTask<GuildStatistics> GetGuildStatisticsAsync(CancellationToken cancellationToken = default);
}
