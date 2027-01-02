// <copyright file="AddFriendAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Messenger;

/// <summary>Asks others to be friends.</summary>
public class AddFriendAction
{
    /// <summary>Asks somebody to be a friend.</summary>
    /// <param name="player">The player.</param>
    /// <param name="friendName">The name of the other one.</param>
    /// <returns>The task.</returns>
    public async ValueTask AddFriendAsync(Player player, string friendName)
    {
        if (player.SelectedCharacter is not { } character || player.GameContext is not IGameServerContext context)
        {
            return;
        }

        using (var names = context.PersistenceContextProvider.CreateNewFriendServerContext())
        {
            if (!await names.CharacterExistsAsync(friendName).ConfigureAwait(false))
            {
                player.ShowMessage(() => string.Format(PlayerMessage.CharacterNotFound, friendName));
                return;
            }
        }

        using (var characters = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration))
        {
            if (await characters.GetCharacterSummaryAsync(friendName).ConfigureAwait(false) is null)
            {
                // It's a bot, which never answers.
                return;
            }
        }

        if (await context.FriendServer.FriendRequestAsync(character.Name, friendName).ConfigureAwait(false))
        {
            player.Show<IFriendAddedPlugIn>(x => x.FriendAddedAsync(friendName));
            return;
        }

        player.ShowMessage(() => player.GetText("The friend request couldn't be sent. Please try again.", "Không thể gửi lời mời kết bạn. Vui lòng thử lại."));
    }
}
