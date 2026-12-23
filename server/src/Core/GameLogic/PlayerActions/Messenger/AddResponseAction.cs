// <copyright file="AddResponseAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;

/// <summary>Answers to somebody who wants to be a friend.</summary>
public class AddResponseAction
{
    /// <summary>Answers to somebody.</summary>
    /// <remarks>Unconfirmed: the server for friends also gets to know a no.</remarks>
    /// <param name="player">The player.</param>
    /// <param name="requesterName">The name of the other one.</param>
    /// <param name="accepted">Whether they are friends now.</param>
    /// <returns>The task.</returns>
    public async ValueTask ProceedResponseAsync(Player player, string requesterName, bool accepted)
    {
        if (string.IsNullOrEmpty(requesterName) || player.SelectedCharacter is not { } character || player.GameContext is not IGameServerContext context)
        {
            return;
        }

        if (accepted)
        {
            player.Show<IFriendAddedPlugIn>(x => x.FriendAddedAsync(requesterName));
        }

        await context.FriendServer.FriendResponseAsync(character.Name, requesterName, accepted).ConfigureAwait(false);
    }
}
