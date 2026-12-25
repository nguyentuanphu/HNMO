// <copyright file="IFriendNotifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.FriendServer;

using HNMO.Interfaces;

/// <summary>
/// Dispatches friend-system notifications from <see cref="FriendServer"/> to active game servers.
/// </summary>
public interface IFriendNotifier
{
    /// <summary>
    /// Broadcasts an incoming letter header to game servers.
    /// </summary>
    /// <param name="letter">The persisted letter header.</param>
    /// <returns>A task representing the asynchronous notification.</returns>
    ValueTask ForwardLetterAsync(LetterHeader letter);

    /// <summary>
    /// Delivers a pending friend request notification to the server hosting the receiver.
    /// </summary>
    /// <param name="requester">The requesting character name.</param>
    /// <param name="receiver">The target character name.</param>
    /// <param name="serverId">The target game server identifier.</param>
    /// <returns>A task representing the asynchronous notification.</returns>
    ValueTask FriendRequestAsync(string requester, string receiver, int serverId);

    /// <summary>
    /// Sends initial friend and open-request lists to the game server where a character entered.
    /// </summary>
    /// <param name="serverId">The target game server identifier.</param>
    /// <param name="initializationData">The messenger initialization payload.</param>
    /// <returns>A task representing the asynchronous notification.</returns>
    ValueTask InitializeMessengerAsync(int serverId, MessengerInitializationData initializationData);

    /// <summary>
    /// Notifies a player's game server that a friend's online server state changed.
    /// </summary>
    /// <param name="serverId">The game server hosting <paramref name="player"/>.</param>
    /// <param name="player">The observer character name.</param>
    /// <param name="friend">The friend character name whose state changed.</param>
    /// <param name="friendServerId">The friend's reported server state.</param>
    /// <returns>A task representing the asynchronous notification.</returns>
    ValueTask FriendOnlineStateChangedAsync(int serverId, string player, string friend, int friendServerId);

    /// <summary>
    /// Delivers chat-room connection credentials to a participant's game server.
    /// </summary>
    /// <param name="serverId">The game server hosting the participant.</param>
    /// <param name="playerAuthenticationInfo">The issued chat-server authentication ticket.</param>
    /// <param name="friendName">The peer character name.</param>
    /// <returns>A task representing the asynchronous notification.</returns>
    ValueTask ChatRoomCreatedAsync(int serverId, ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName);
}
