// <copyright file="IGuildServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Collections.Immutable;

/// <summary>Manages guilds, their members, alliances and rivals. Its numeric identifiers are valid only while it runs.</summary>
public interface IGuildServer
{
    /// <summary>Determines whether a guild exists.</summary>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns><c>true</c>, if it exists.</returns>
    ValueTask<bool> GuildExistsAsync(string guildName);

    /// <summary>Gets a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The guild, if it exists.</returns>
    ValueTask<Guild?> GetGuildAsync(uint guildId);

    /// <summary>Gets the identifier of a guild.</summary>
    /// <param name="persistentGuildId">The persistent identifier.</param>
    /// <returns>The identifier.</returns>
    ValueTask<uint> GetGuildIdAsync(Guid persistentGuildId);

    /// <summary>Gets the persistent identifier of a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The persistent identifier, if the guild exists.</returns>
    ValueTask<Guid?> GetPersistentGuildIdAsync(uint guildId);

    /// <summary>Gets the persistent identifier of a guild by its name.</summary>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The persistent identifier, if the guild exists.</returns>
    ValueTask<Guid?> GetPersistentGuildIdByNameAsync(string guildName);

    /// <summary>Gets the name of a guild.</summary>
    /// <param name="persistentGuildId">The persistent identifier.</param>
    /// <returns>The name, if the guild exists.</returns>
    ValueTask<string?> GetPersistentGuildNameAsync(Guid persistentGuildId);

    /// <summary>Gets the names of several guilds.</summary>
    /// <param name="persistentGuildIds">The persistent identifiers.</param>
    /// <returns>The names.</returns>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetPersistentGuildNamesAsync(IReadOnlyCollection<Guid> persistentGuildIds);

    /// <summary>Gets the persistent identifier of the leading guild of an alliance.</summary>
    /// <param name="guildId">The identifier of a guild.</param>
    /// <returns>The persistent identifier, if there is one.</returns>
    ValueTask<Guid?> GetPersistentAllianceMasterGuildIdAsync(uint guildId);

    /// <summary>Gets the identifier of a guild by its name.</summary>
    /// <param name="guildName">The name of the guild.</param>
    /// <returns>The identifier.</returns>
    ValueTask<uint> GetGuildIdByNameAsync(string guildName);

    /// <summary>Creates a guild.</summary>
    /// <param name="name">The name of the guild.</param>
    /// <param name="masterName">The name of the guild master.</param>
    /// <param name="masterId">The identifier of the guild master.</param>
    /// <param name="logo">The logo.</param>
    /// <param name="serverId">The identifier of the game server of the guild master.</param>
    /// <returns><c>true</c>, if it was created.</returns>
    ValueTask<bool> CreateGuildAsync(string name, string masterName, Guid masterId, byte[] logo, byte serverId);

    /// <summary>Adds a member to a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="role">The position.</param>
    /// <param name="serverId">The identifier of the game server of the character.</param>
    /// <returns><c>true</c>, if the member was added and saved; otherwise, <c>false</c>.</returns>
    ValueTask<bool> CreateGuildMemberAsync(uint guildId, Guid characterId, string characterName, GuildPosition role, byte serverId);

    /// <summary>Changes the position of a member.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="role">The new position.</param>
    /// <returns>The task.</returns>
    ValueTask ChangeGuildMemberPositionAsync(uint guildId, Guid characterId, GuildPosition role);

    /// <summary>Changes the position of a member by the name.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="role">The new position.</param>
    /// <param name="masterTotalLevel">The total level of the guild master, on which the number of battle masters depends.</param>
    /// <returns><c>true</c>, if it was changed.</returns>
    ValueTask<bool> ChangeGuildMemberPositionByNameAsync(uint guildId, string characterName, GuildPosition role, int masterTotalLevel);

    /// <summary>Handles that a player entered the game.</summary>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerEnteredGameAsync(Guid characterId, string characterName, byte serverId);

    /// <summary>Handles that a member left the game.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="guildMemberId">The identifier of the member.</param>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <returns>The task.</returns>
    ValueTask GuildMemberLeftGameAsync(uint guildId, Guid guildMemberId, byte serverId);

    /// <summary>Gets the members of a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The members.</returns>
    ValueTask<IImmutableList<GuildListEntry>> GetGuildListAsync(uint guildId);

    /// <summary>Removes a member from a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="playerName">The name of the character.</param>
    /// <returns>The task.</returns>
    ValueTask KickMemberAsync(uint guildId, string playerName);

    /// <summary>Gets the position of a character in its guild.</summary>
    /// <param name="characterId">The identifier of the character.</param>
    /// <returns>The position.</returns>
    ValueTask<GuildPosition> GetGuildPositionAsync(Guid characterId);

    /// <summary>Increases the score of a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="amount">The additional score.</param>
    /// <returns>The task.</returns>
    ValueTask IncreaseGuildScoreAsync(uint guildId, int amount);

    /// <summary>Adds a guild to an alliance.</summary>
    /// <param name="masterGuildId">The identifier of the leading guild.</param>
    /// <param name="targetGuildId">The identifier of the other guild.</param>
    /// <returns>The result.</returns>
    ValueTask<AllianceCreationResult> CreateAllianceAsync(uint masterGuildId, uint targetGuildId);

    /// <summary>Removes a guild from its alliance.</summary>
    /// <param name="targetGuildId">The identifier of the guild.</param>
    /// <returns><c>true</c>, if it was removed.</returns>
    ValueTask<bool> RemoveAllianceAsync(uint targetGuildId);

    /// <summary>Gets the guilds of an alliance.</summary>
    /// <param name="guildId">The identifier of a guild.</param>
    /// <returns>The guilds.</returns>
    ValueTask<IImmutableList<AllianceGuildEntry>> GetAllianceGuildsAsync(uint guildId);

    /// <summary>Determines whether a guild leads an alliance.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns><c>true</c>, if it leads an alliance.</returns>
    ValueTask<bool> IsAllianceMasterAsync(uint guildId);

    /// <summary>Makes two guilds rivals or ends that.</summary>
    /// <param name="guildIdA">The identifier of the first guild.</param>
    /// <param name="guildIdB">The identifier of the second guild.</param>
    /// <param name="create">If set to <c>true</c>, they become rivals.</param>
    /// <returns><c>true</c>, if it was changed.</returns>
    ValueTask<bool> SetHostilityAsync(uint guildIdA, uint guildIdB, bool create);

    /// <summary>Gets the relationship of two guilds.</summary>
    /// <param name="guild1">The identifier of the first guild.</param>
    /// <param name="guild2">The identifier of the second guild.</param>
    /// <returns>The relationship.</returns>
    ValueTask<GuildRelationship> GetGuildRelationshipAsync(uint guild1, uint guild2);
}
