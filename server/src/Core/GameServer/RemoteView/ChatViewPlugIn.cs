// <copyright file="ChatViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows what others say.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// A text which doesn't fit into one packet isn't shown, because it isn't divided.
/// Missing: messages which come from outside of the game, and the mark in the chat of players with a VIP status, because both are HNMO originals.
/// </remarks>
[PlugIn]
[Guid("F0B5BAD4-B97C-49F1-84E0-25EDC796B0E4")]
public class ChatViewPlugIn(RemotePlayer player) : IChatViewPlugIn
{
    /// <summary>The client takes one mark away from the messages of a gens.</summary>
    private const string GensMark = "$";

    /// <inheritdoc />
    public ValueTask ChatMessageAsync(string message, string sender, ChatMessageType type) => player.Connection.SendChatMessageAsync(
        type == ChatMessageType.Whisper ? ChatMessage.ChatMessageType.Whisper : ChatMessage.ChatMessageType.Normal,
        sender,
        type == ChatMessageType.Gens && message.StartsWith(GensMark, StringComparison.Ordinal) ? GensMark + message : message);
}
