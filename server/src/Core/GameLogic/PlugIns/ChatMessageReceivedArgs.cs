// <copyright file="ChatMessageReceivedArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.GameLogic.Views;

/// <summary>A message which others are about to see.</summary>
/// <param name="sender">The player who has written it.</param>
/// <param name="message">The message.</param>
/// <param name="messageType">The kind of message.</param>
public class ChatMessageReceivedArgs(Player sender, string message, ChatMessageType messageType) : CancelEventArgs
{
    /// <summary>Gets the player who has written it.</summary>
    public Player Sender { get; } = sender;

    /// <summary>Gets the message.</summary>
    public string Message { get; } = message;

    /// <summary>Gets the kind of message.</summary>
    public ChatMessageType MessageType { get; } = messageType;
}
