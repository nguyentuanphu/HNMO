// <copyright file="ChatMessageGlobalNotificationProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Shows a message of a game master to everybody on the server, in gold in the middle of the screen.</summary>
public class ChatMessageGlobalNotificationProcessor : IChatMessageProcessor
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: nothing happens for others, and the message is shown without its first character.</remarks>
    public async ValueTask ProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, type) = (content.Message[1..], ChatMessageType.GlobalNotification);
        if (sender.SelectedCharacter is not { CharacterStatus: >= CharacterStatus.GameMaster } || !await sender.MaySendAsync(message, type).ConfigureAwait(false))
        {
            return;
        }

        foreach (var player in await sender.GameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            player.Show<IShowMessagePlugIn>(x => x.ShowMessageAsync(message, MessageType.GoldenCenter));
        }

        await sender.NotifyChatMessageSentAsync(message, type).ConfigureAwait(false);
    }
}
