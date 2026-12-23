// <copyright file="WhisperMessageReceivedArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.GameLogic.Views;

/// <summary>A message which another player is about to see.</summary>
/// <param name="sender">The player who has written it.</param>
/// <param name="message">The message.</param>
/// <param name="receiver">The other player.</param>
public class WhisperMessageReceivedArgs(Player sender, string message, Player receiver) : ChatMessageReceivedArgs(sender, message, ChatMessageType.Whisper)
{
    /// <summary>Gets the player who gets the message.</summary>
    public Player Receiver { get; } = receiver;
}
