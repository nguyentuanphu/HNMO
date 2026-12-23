// <copyright file="IChatMessageProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

/// <summary>Gives one kind of message to those who may see it.</summary>
public interface IChatMessageProcessor
{
    /// <summary>Gives a message to the others.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="content">The whole message, and the name which came with it.</param>
    /// <returns>The task.</returns>
    ValueTask ProcessMessageAsync(Player sender, (string Message, string PlayerName) content);
}
