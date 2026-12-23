// <copyright file="ChatMessageAllianceProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Views;

/// <summary>Shows a message to all guilds of the alliance. Their members can be on other servers.</summary>
public class ChatMessageAllianceProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    public override async ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, type) = (content.Message, ChatMessageType.Alliance);
        if (sender.GuildStatus is { } guild && sender.GameContext is IGameServerContext context && await sender.MaySendAsync(message, type).ConfigureAwait(false))
        {
            await context.EventPublisher.AllianceMessageAsync(guild.GuildId, sender.Name, message).ConfigureAwait(false);
            await sender.NotifyChatMessageSentAsync(message, type).ConfigureAwait(false);
        }
    }
}
