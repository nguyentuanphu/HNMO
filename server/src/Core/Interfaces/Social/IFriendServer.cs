// <copyright file="IFriendServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Manages friends, their chats and letters.</summary>
public interface IFriendServer
{
    /// <summary>Forwards a letter to its receiver.</summary>
    /// <param name="letter">The letter.</param>
    /// <returns>The task.</returns>
    ValueTask ForwardLetterAsync(LetterHeader letter);

    /// <summary>Answers a friend request.</summary>
    /// <param name="characterName">The name of the answering character.</param>
    /// <param name="friendName">The name of the character who asked.</param>
    /// <param name="accepted">If set to <c>true</c>, the request is accepted.</param>
    /// <returns>The task.</returns>
    ValueTask FriendResponseAsync(string characterName, string friendName, bool accepted);

    /// <summary>Handles that a player entered the game.</summary>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerEnteredGameAsync(byte serverId, Guid characterId, string characterName);

    /// <summary>Handles that a player left the game.</summary>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerLeftGameAsync(Guid characterId, string characterName);

    /// <summary>Shows a player to friends as online or hides the player.</summary>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="isVisible">If set to <c>true</c>, the player is shown.</param>
    /// <returns>The task.</returns>
    ValueTask SetPlayerVisibilityStateAsync(byte serverId, Guid characterId, string characterName, bool isVisible);

    /// <summary>Determines whether somebody is a friend.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="friendName">The name of the other character.</param>
    /// <returns><c>true</c>, if the other character is a friend.</returns>
    ValueTask<bool> IsFriendAsync(string characterName, string friendName);

    /// <summary>Asks somebody to be a friend.</summary>
    /// <param name="playerName">The name of the asking character.</param>
    /// <param name="friendName">The name of the asked character.</param>
    /// <returns>The result of the request.</returns>
    ValueTask<bool> FriendRequestAsync(string playerName, string friendName);

    /// <summary>Deletes a friend.</summary>
    /// <param name="name">The name of the character.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <returns><c>true</c>, if the friendship was deleted and persisted.</returns>
    ValueTask<bool> DeleteFriendAsync(string name, string friendName);

    /// <summary>Creates a chat room for two friends.</summary>
    /// <param name="playerName">The name of the character.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <returns>The task.</returns>
    ValueTask CreateChatRoomAsync(string playerName, string friendName);

    /// <summary>Invites a friend to a chat room.</summary>
    /// <param name="selectedCharacterName">The name of the character.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <param name="roomNumber">The number of the room.</param>
    /// <returns><c>true</c>, if the friend was invited.</returns>
    ValueTask<bool> InviteFriendToChatRoomAsync(string selectedCharacterName, string friendName, ushort roomNumber);

    /// <summary>Gets the game server of a character.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The identifier of the game server, if there is one.</returns>
    ValueTask<byte?> GetOnlineServerIdAsync(string characterName);
}
