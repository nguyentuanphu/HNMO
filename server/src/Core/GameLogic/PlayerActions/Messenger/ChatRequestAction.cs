// <copyright file="ChatRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;

/// <summary>Opens rooms where friends chat.</summary>
public class ChatRequestAction
{
    /// <summary>Opens a room for the player and a friend. The server for friends tells both about it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <returns>The task.</returns>
    public async ValueTask RequestChatAsync(Player player, string friendName)
    {
        if (player.SelectedCharacter is { } character && player.GameContext is IGameServerContext context)
        {
            await context.FriendServer.CreateChatRoomAsync(character.Name, friendName).ConfigureAwait(false);
        }
    }

    /// <summary>Invites one more friend into a room.</summary>
    /// <param name="player">The player.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <param name="roomId">The number of the room.</param>
    /// <param name="requestId">The number by which the client knows what it has asked for.</param>
    /// <returns>The task.</returns>
    public async ValueTask InviteFriendToChatAsync(Player player, string friendName, ushort roomId, uint requestId)
    {
        if (player.SelectedCharacter is not { } character || player.GameContext is not IGameServerContext context)
        {
            return;
        }

        var result = await context.FriendServer.InviteFriendToChatRoomAsync(character.Name, friendName, roomId).ConfigureAwait(false);
        player.Show<IShowFriendInvitationResultPlugIn>(x => x.ShowFriendInvitationResultAsync(result, requestId));
    }
}
