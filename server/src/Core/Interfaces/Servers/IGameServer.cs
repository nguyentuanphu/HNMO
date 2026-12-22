// <copyright file="IGameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A server on which players play.</summary>
/// <remarks>
/// Unconfirmed: the return types of the methods without a given result, and what the three methods with a default do when a server doesn't
/// have its own version. Only their signatures and that they have a default are specified.
/// </remarks>
public interface IGameServer : IManageableServer, IFriendSystemSubscriber
{
    /// <summary>Sends a message to all players.</summary>
    /// <param name="message">The message.</param>
    /// <param name="messageType">The way in which it is shown.</param>
    /// <returns>The task.</returns>
    ValueTask SendGlobalMessageAsync(string message, MessageType messageType);

    /// <summary>Handles that somebody tried to log in with an account which is already in use.</summary>
    /// <param name="serverId">The identifier of the server on which the account is in use.</param>
    /// <param name="loginName">The login name.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName);

    /// <summary>Sends a message to the members of a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="sender">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    ValueTask GuildChatMessageAsync(uint guildId, string sender, string message);

    /// <summary>Sends a message to the members of an alliance.</summary>
    /// <param name="guildId">The identifier of the guild of the sender.</param>
    /// <param name="sender">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    ValueTask AllianceChatMessageAsync(uint guildId, string sender, string message);

    /// <summary>Sends a message to the world.</summary>
    /// <param name="sender">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    ValueTask WorldChatMessageAsync(string sender, string message);

    /// <summary>Disconnects a player.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <returns><c>true</c>, if the player was disconnected.</returns>
    ValueTask<bool> DisconnectPlayerAsync(string playerName);

    /// <summary>Disconnects an account.</summary>
    /// <param name="accountName">The login name.</param>
    /// <returns><c>true</c>, if the account was disconnected.</returns>
    ValueTask<bool> DisconnectAccountAsync(string accountName);

    /// <summary>Disconnects an account, tells the reason and blocks it for a while.</summary>
    /// <param name="accountName">The login name.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="blockMinutes">The minutes for which it is blocked.</param>
    /// <returns><c>true</c>, if the account was disconnected.</returns>
    /// <remarks>The default only disconnects. It neither tells the reason nor blocks the account, so <c>true</c> doesn't mean that it is blocked.</remarks>
    ValueTask<bool> DisconnectAccountAsync(string accountName, string? reason, int blockMinutes = 0) => this.DisconnectAccountAsync(accountName);

    /// <summary>Bans a player.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <returns><c>true</c>, if the player was banned.</returns>
    ValueTask<bool> BanPlayerAsync(string playerName);

    /// <summary>Tells a player the guild and the position in it.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="guildStatus">The guild and the position.</param>
    /// <returns>The task.</returns>
    ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus guildStatus);

    /// <summary>Handles that a player was removed from the guild.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <returns>The task.</returns>
    ValueTask GuildPlayerKickedAsync(string playerName);

    /// <summary>Handles that a guild was deleted.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>The task.</returns>
    ValueTask GuildDeletedAsync(uint guildId);

    /// <summary>Handles that a guild joined an alliance.</summary>
    /// <param name="masterGuildId">The identifier of the leading guild.</param>
    /// <param name="memberGuildId">The identifier of the joined guild.</param>
    /// <returns>The task.</returns>
    ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId);

    /// <summary>Handles that a guild left an alliance.</summary>
    /// <param name="masterGuildId">The identifier of the leading guild.</param>
    /// <param name="memberGuildId">The identifier of the other guild.</param>
    /// <returns>The task.</returns>
    ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId);

    /// <summary>Handles that two guilds became rivals, or that they aren't rivals anymore.</summary>
    /// <param name="guildIdA">The identifier of the first guild.</param>
    /// <param name="allianceGuildIdsA">The guilds of its alliance.</param>
    /// <param name="guildIdB">The identifier of the second guild.</param>
    /// <param name="allianceGuildIdsB">The guilds of its alliance.</param>
    /// <param name="created">If set to <c>true</c>, they are rivals now.</param>
    /// <returns>The task.</returns>
    ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created);

    /// <summary>Sends a notice about an update of the host.</summary>
    /// <param name="minutesLeft">The minutes until the update.</param>
    /// <returns>A number. Unconfirmed: the number of players who got the notice.</returns>
    ValueTask<int> SendHostUpdateNoticeAsync(int minutesLeft) => ValueTask.FromResult(0);

    /// <summary>Saves all players.</summary>
    /// <returns>A number. Unconfirmed: the number of saved players.</returns>
    ValueTask<int> SaveAllPlayersAsync() => ValueTask.FromResult(0);
}
