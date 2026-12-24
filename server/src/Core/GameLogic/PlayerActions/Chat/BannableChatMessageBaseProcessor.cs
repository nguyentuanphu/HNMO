// <copyright file="BannableChatMessageBaseProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Properties;

/// <summary>A kind of message which players can be banned from.</summary>
public abstract class BannableChatMessageBaseProcessor : IChatMessageProcessor
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the ban is checked first, and the time which is left is rounded up.</remarks>
    public async ValueTask ProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var context = sender.GameContext;
        if (sender.Account?.ChatBanUntil - context.Clock.UtcNow is { Ticks: > 0 } ban)
        {
            sender.ShowMessage(() => ban.TotalSeconds > 60
                ? string.Format(PlayerMessage.ChatBanMinutesRemaining, Math.Ceiling(ban.TotalMinutes))
                : string.Format(PlayerMessage.ChatBanSecondsRemaining, Math.Ceiling(ban.TotalSeconds)));
            return;
        }

        if (await context.ChatRules.IsAllowedAsync(sender, content.Message).ConfigureAwait(false))
        {
            await this.SubclassProcessMessageAsync(sender, content).ConfigureAwait(false);
        }
    }

    /// <summary>Gives a message to the others. The player may chat.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="content">The whole message, and the name which came with it.</param>
    /// <returns>The task.</returns>
    public abstract ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content);
}
