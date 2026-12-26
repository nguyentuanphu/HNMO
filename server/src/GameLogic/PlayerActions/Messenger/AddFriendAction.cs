// <copyright file="AddFriendAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views.Messenger;

/// <summary>
/// Action to add a friend to the friend list.
/// </summary>
public class AddFriendAction
{
    /// <summary>
    /// Adds the friend to the friend list.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="friendName">Name of the friend.</param>
    public async ValueTask AddFriendAsync(Player player, string friendName)
    {
        var friendServer = (player.GameContext as IGameServerContext)?.FriendServer;
        if (friendServer != null && player.SelectedCharacter is { } character)
        {
            // Bots never interact with the friend list: like a declined request, without hitting IFriendServer. A bot which is online says so.
            if (await IsBotCharacterAsync(player, friendName).ConfigureAwait(false))
            {
                _ = Bots.BotReplies.DeclineAsync(player, player.GameContext.GetPlayerByCharacterName(friendName) ?? PlugIns.Chat.OnlineCharacters.Get(friendName), Bots.BotReplies.Topic.Friend);
                return;
            }

            // A name which no character has would fail silently further down (the friend row gets an
            // empty FriendId and is not saved), while the client already said "request sent".
            if (!await CharacterExistsAsync(player, friendName).ConfigureAwait(false))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterNotFound), friendName).ConfigureAwait(false);
                return;
            }

            bool isNewFriend = await friendServer.FriendRequestAsync(character.Name, friendName).ConfigureAwait(false);
            if (isNewFriend)
            {
                await player.InvokeViewPlugInAsync<IFriendAddedPlugIn>(p => p.FriendAddedAsync(friendName)).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask<bool> CharacterExistsAsync(Player player, string characterName)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewFriendServerContext();
        return await context.CharacterExistsAsync(characterName).ConfigureAwait(false);
    }

    private static async ValueTask<bool> IsBotCharacterAsync(Player player, string characterName)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var account = await context.GetAccountByCharacterNameAsync(characterName).ConfigureAwait(false);
        return account?.IsBot == true;
    }
}
