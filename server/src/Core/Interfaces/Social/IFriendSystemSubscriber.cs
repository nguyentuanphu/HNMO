// <copyright file="IFriendSystemSubscriber.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Is told about friends, letters and chats of its players.</summary>
public interface IFriendSystemSubscriber
{
    /// <summary>Handles a new letter.</summary>
    /// <param name="letter">The letter.</param>
    /// <returns>The task.</returns>
    ValueTask LetterReceivedAsync(LetterHeader letter);

    /// <summary>Handles a friend request.</summary>
    /// <param name="requester">The name of the asking character.</param>
    /// <param name="receiver">The name of the asked character.</param>
    /// <returns>The task.</returns>
    ValueTask FriendRequestAsync(string requester, string receiver);

    /// <summary>Handles that a friend went online or offline.</summary>
    /// <param name="player">The name of the character who is told.</param>
    /// <param name="friend">The name of the friend.</param>
    /// <param name="serverId">The identifier of the friend's game server or a value of <see cref="SpecialServerId"/>.</param>
    /// <returns>The task.</returns>
    ValueTask FriendOnlineStateChangedAsync(string player, string friend, int serverId);

    /// <summary>Handles a new chat room.</summary>
    /// <param name="playerAuthenticationInfo">What the player needs to enter the room.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <returns>The task.</returns>
    ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName);

    /// <summary>Gives a player the list of friends after entering the game.</summary>
    /// <param name="initializationData">The friends and requests.</param>
    /// <returns>The task.</returns>
    ValueTask InitializeMessengerAsync(MessengerInitializationData initializationData);
}
