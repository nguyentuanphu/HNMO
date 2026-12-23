// <copyright file="IChatMessageSentPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;

/// <summary>Is called after a message of a player was sent.</summary>
[Guid("2CD21C08-8C0E-4534-A6C4-730FE77A9427")]
[PlugInPoint("Chat message sent", "Is called after a message was sent.")]
public interface IChatMessageSentPlugIn
{
    /// <summary>Is called after it has happened.</summary>
    /// <param name="sender">The player who has written it.</param>
    /// <param name="message">The message.</param>
    /// <param name="messageType">The kind of message.</param>
    /// <param name="receiver">The only player who sees it, if it was whispered.</param>
    /// <returns>The task.</returns>
    ValueTask ChatMessageSentAsync(Player sender, string message, ChatMessageType messageType, Player? receiver);
}
