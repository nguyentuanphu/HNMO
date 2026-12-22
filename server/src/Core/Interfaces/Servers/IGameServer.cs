// <copyright file="IGameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>A server on which players play.</summary>
/// <remarks>
/// Unconfirmed: one spec also has the context of the game here, but others give it by an own interface. The return types of the callbacks
/// aren't specified.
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

    /// <summary>Determines whether a player is connected.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <returns><c>true</c>, if the player is connected.</returns>
    ValueTask<bool> IsPlayerConnectedAsync(string playerName);

    /// <summary>Determines whether an account is online.</summary>
    /// <param name="accountName">The login name.</param>
    /// <returns><c>true</c>, if the account is online.</returns>
    ValueTask<bool> IsAccountOnlineAsync(string accountName);

    /// <summary>Disconnects a player.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <returns><c>true</c>, if the player was disconnected.</returns>
    ValueTask<bool> DisconnectPlayerAsync(string playerName);

    /// <summary>Disconnects an account.</summary>
    /// <param name="accountName">The login name.</param>
    /// <returns><c>true</c>, if the account was disconnected.</returns>
    ValueTask<bool> DisconnectAccountAsync(string accountName);

    /// <summary>Disconnects an account and tells the reason.</summary>
    /// <param name="accountName">The login name.</param>
    /// <param name="reason">The reason.</param>
    /// <returns><c>true</c>, if the account was disconnected.</returns>
    ValueTask<bool> DisconnectAccountAsync(string accountName, string? reason);

    /// <summary>Bans a player.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <returns><c>true</c>, if the player was banned.</returns>
    ValueTask<bool> BanPlayerAsync(string playerName);

    /// <summary>Tells a player the guild and the position in it.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="status">The guild and the position.</param>
    /// <returns>The task.</returns>
    ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus status);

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
    /// <param name="guildIdB">The identifier of the second guild.</param>
    /// <param name="created">If set to <c>true</c>, they are rivals now.</param>
    /// <returns>The task.</returns>
    ValueTask GuildHostilityChangedAsync(uint guildIdA, uint guildIdB, bool created);

    /// <summary>Shows a sliding notice to all players.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
#pragma warning disable VSTHRD200 // The name is part of the contract.
    ValueTask SlideNotice(string message);
#pragma warning restore VSTHRD200

    /// <summary>Sends a notice about an update of the host.</summary>
    /// <param name="englishMessage">The message in English.</param>
    /// <param name="vietnameseMessage">The message in Vietnamese.</param>
    /// <returns>The task.</returns>
    ValueTask SendHostUpdateNoticeAsync(string englishMessage, string vietnameseMessage);

    /// <summary>Saves all players.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A number. Unconfirmed: the number of saved players.</returns>
    ValueTask<int> SaveAllPlayersAsync(CancellationToken cancellationToken = default);
}
