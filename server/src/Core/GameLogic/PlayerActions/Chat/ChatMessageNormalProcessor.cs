// <copyright file="ChatMessageNormalProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Views;

/// <summary>Shows a message to everybody who sees the player.</summary>
public class ChatMessageNormalProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the own client gets it, too.</remarks>
    public override async ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, type) = (content.Message, ChatMessageType.Normal);
        if (await sender.MaySendAsync(message, type).ConfigureAwait(false))
        {
            await sender.ForEachWorldObserverAsync<IChatViewPlugIn>(x => x.ChatMessageAsync(message, sender.Name, type), true).ConfigureAwait(false);
            await sender.NotifyChatMessageSentAsync(message, type).ConfigureAwait(false);
        }
    }
}
