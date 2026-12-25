// <copyright file="IGuildChangePublisher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GuildServer;

using HNMO.Interfaces;

/// <summary>
/// Publishes guild membership, lifecycle, alliance, and hostility notifications to realm game servers.
/// </summary>
public interface IGuildChangePublisher
{
    /// <summary>
    /// Broadcasts that a member was removed from a guild.
    /// </summary>
    /// <param name="playerName">The kicked character name.</param>
    /// <returns>A task representing the asynchronous broadcast.</returns>
    ValueTask GuildPlayerKickedAsync(string playerName);

    /// <summary>
    /// Broadcasts that a guild was deleted.
    /// </summary>
    /// <param name="guildId">The runtime guild identifier.</param>
    /// <returns>A task representing the asynchronous broadcast.</returns>
    ValueTask GuildDeletedAsync(uint guildId);

    /// <summary>
    /// Notifies a specific game server of a character's current guild assignment and role.
    /// </summary>
    /// <param name="serverId">The target game server identifier.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="status">The assigned guild status.</param>
    /// <returns>A task representing the asynchronous notification.</returns>
    ValueTask AssignGuildToPlayerAsync(byte serverId, string characterName, GuildMemberStatus status);

    /// <summary>
    /// Broadcasts that a guild joined or formed an alliance.
    /// </summary>
    /// <param name="masterGuildId">The runtime identifier of the alliance master guild.</param>
    /// <param name="memberGuildId">The runtime identifier of the added guild.</param>
    /// <returns>A task representing the asynchronous broadcast.</returns>
    ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId);

    /// <summary>
    /// Broadcasts that an alliance or alliance membership was dissolved.
    /// </summary>
    /// <param name="masterGuildId">The runtime identifier of the alliance master guild.</param>
    /// <param name="memberGuildId">The runtime identifier of the removed guild (equals master when disbanding all).</param>
    /// <returns>A task representing the asynchronous broadcast.</returns>
    ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId);

    /// <summary>
    /// Broadcasts that hostility between two guilds or alliances changed.
    /// </summary>
    /// <param name="guildIdA">The first guild runtime identifier.</param>
    /// <param name="allianceGuildIdsA">All affected runtime guild identifiers on side A.</param>
    /// <param name="guildIdB">The second guild runtime identifier.</param>
    /// <param name="allianceGuildIdsB">All affected runtime guild identifiers on side B.</param>
    /// <param name="created"><see langword="true"/> when hostility became active; <see langword="false"/> when cleared.</param>
    /// <returns>A task representing the asynchronous broadcast.</returns>
    ValueTask GuildHostilityChangedAsync(
        uint guildIdA,
        IReadOnlyList<uint> allianceGuildIdsA,
        uint guildIdB,
        IReadOnlyList<uint> allianceGuildIdsB,
        bool created);
}
