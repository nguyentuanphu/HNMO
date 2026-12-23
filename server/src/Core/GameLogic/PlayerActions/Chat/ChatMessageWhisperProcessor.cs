// <copyright file="ChatMessageWhisperProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Shows a message to one player.</summary>
public class ChatMessageWhisperProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the name counts in upper and lower case.</remarks>
    public override async ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, name) = content;
        var players = await sender.GameContext.GetPlayersAsync().ConfigureAwait(false);
        if (players.FirstOrDefault(x => string.Equals(x.SelectedCharacter?.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } receiver)
        {
            if (!await sender.GameContext.ChatRules.TryWhisperElsewhereAsync(sender, name, message).ConfigureAwait(false))
            {
                sender.ShowMessage(string.Format(PlayerMessage.WhisperReceiverNotInGame, name));
            }

            return;
        }

        if (await sender.MayWhisperAsync(message, receiver).ConfigureAwait(false))
        {
            receiver.Show<IChatViewPlugIn>(x => x.ChatMessageAsync(message, sender.Name, ChatMessageType.Whisper));
            await sender.NotifyChatMessageSentAsync(message, ChatMessageType.Whisper, receiver).ConfigureAwait(false);
        }
    }
}
