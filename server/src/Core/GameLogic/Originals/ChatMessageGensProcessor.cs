// <copyright file="ChatMessageGensProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

/// <summary>A stand-in for the chat of the families of HNMO. Nobody is in one here, so nobody sees the message.</summary>
public class ChatMessageGensProcessor : BannableChatMessageBaseProcessor
{
    /// <inheritdoc />
    public override ValueTask SubclassProcessMessageAsync(Player sender, (string Message, string PlayerName) content) => default;
}
