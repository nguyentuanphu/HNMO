// <copyright file="ChatMessageGuildProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Views;

/// <summary>Shows a message to the guild. Its members can be on other servers.</summary>
public class ChatMessageGuildProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    public override async ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, type) = (content.Message, ChatMessageType.Guild);
        if (sender.GuildStatus is { } guild && sender.GameContext is IGameServerContext context && await sender.MaySendAsync(message, type).ConfigureAwait(false))
        {
            await context.EventPublisher.GuildMessageAsync(guild.GuildId, sender.Name, message).ConfigureAwait(false);
            await sender.NotifyChatMessageSentAsync(message, type).ConfigureAwait(false);
        }
    }
}
