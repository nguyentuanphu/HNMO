// <copyright file="ChatMessageGensProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Views;

/// <summary>Shows a message to the gens of the player. Only members on the same server see it.</summary>
public class ChatMessageGensProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    public override async ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, type) = (content.Message, ChatMessageType.Gens);
        var gens = GensRegister.GetGens(sender);
        if (gens == GensType.None
            || GensRegister.GetSettings(sender.GameContext) is null
            || !await sender.MaySendAsync(message, type).ConfigureAwait(false))
        {
            return;
        }

        foreach (var member in (await sender.GameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => GensRegister.GetGens(x) == gens))
        {
            member.Show<IChatViewPlugIn>(x => x.ChatMessageAsync(message, sender.Name, type));
        }

        await sender.NotifyChatMessageSentAsync(message, type).ConfigureAwait(false);
    }
}
