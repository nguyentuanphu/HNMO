// <copyright file="BannableChatMessageBaseProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

/// <summary>A kind of message which players can be banned from.</summary>
public abstract class BannableChatMessageBaseProcessor : IChatMessageProcessor
{
    /// <inheritdoc />
    public async ValueTask ProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        if (await ChatPermission.TryPrepareMessageAsync(sender, content.Message).ConfigureAwait(false) is { } filtered)
        {
            await this.SubclassProcessMessageAsync(sender, (filtered, content.PlayerName)).ConfigureAwait(false);
        }
    }

    /// <summary>Gives a message to the others. The player may chat.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="content">The whole message, and the name which came with it.</param>
    /// <returns>The task.</returns>
    public abstract ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content);
}
