// <copyright file="DeleteFriendAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;

/// <summary>Ends friendships.</summary>
public class DeleteFriendAction
{
    /// <summary>Ends a friendship.</summary>
    /// <param name="player">The player.</param>
    /// <param name="friendName">The name of the friend.</param>
    /// <returns>The task.</returns>
    public async ValueTask DeleteFriendAsync(Player player, string friendName)
    {
        if (player.SelectedCharacter is not { } character || player.GameContext is not IGameServerContext context)
        {
            return;
        }

        if (!await context.FriendServer.DeleteFriendAsync(character.Name, friendName).ConfigureAwait(false))
        {
            player.ShowMessage(() => player.GetText("The friend couldn't be removed. Please try again.", "Không thể xóa bạn. Vui lòng thử lại."));
            return;
        }

        player.Show<IFriendDeletedPlugIn>(x => x.FriendDeletedAsync(friendName));
    }
}
