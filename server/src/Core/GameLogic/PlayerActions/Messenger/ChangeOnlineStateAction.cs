// <copyright file="ChangeOnlineStateAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

/// <summary>Changes whether friends see that a player is in the game.</summary>
public class ChangeOnlineStateAction
{
    /// <summary>Changes whether friends see the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="online">Whether they do.</param>
    /// <returns>The task.</returns>
    public async ValueTask SetOnlineStateAsync(Player player, bool online)
    {
        player.OnlineAsFriend = online;
        if (player.SelectedCharacter is { } character && player.GameContext is IGameServerContext context)
        {
            await context.FriendServer.SetPlayerVisibilityStateAsync(context.Id, character.Id, character.Name, online).ConfigureAwait(false);
        }
    }
}
