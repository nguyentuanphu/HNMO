// <copyright file="ChatMessagePartyProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Views;

/// <summary>Shows a message to the party.</summary>
public class ChatMessagePartyProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    public override async ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, type) = (content.Message, ChatMessageType.Party);
        if (sender.Party is { } party && await sender.MaySendAsync(message, type).ConfigureAwait(false))
        {
            foreach (var member in party.PartyList.OfType<Player>())
            {
                member.Show<IChatViewPlugIn>(x => x.ChatMessageAsync(message, sender.Name, type));
            }

            await sender.NotifyChatMessageSentAsync(message, type).ConfigureAwait(false);
        }
    }
}
