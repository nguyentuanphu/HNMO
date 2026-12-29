// <copyright file="ChatViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows what others say.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// A text which doesn't fit into one packet isn't shown, because it isn't divided.
/// Missing: the mark in the chat of players with a VIP status, because it's an HNMO original.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatViewPlugIn_Name), Description = nameof(PlugInResources.ChatViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F0B5BAD4-B97C-49F1-84E0-25EDC796B0E4")]
public class ChatViewPlugIn(RemotePlayer player) : IChatViewPlugIn
{
    /// <summary>The client takes one mark away from the messages of a gens.</summary>
    private const string GensMark = "$";

    /// <summary>The marks of the messages for a guild or an alliance.</summary>
    private const char GuildMark = '@';

    /// <summary>Maximum UTF-8 byte length of the sender field in <see cref="ChatMessage"/>.</summary>
    private const int MaxSenderBytes = 10;

    /// <summary>Maximum UTF-8 byte length of the message body in a <c>C1</c> <see cref="ChatMessage"/> frame.</summary>
    private const int MaxMessageBytes = byte.MaxValue - 14;

    /// <inheritdoc />
    public async ValueTask ChatMessageAsync(string message, string sender, ChatMessageType type)
    {
        if (type is ChatMessageType.Guild or ChatMessageType.Alliance
            && BridgedChatSender.IsBridged(sender)
            && player.ViewPlugIns.GetPlugIn<IDiscordIntegrationViewPlugIn>() is { } view
            && await view.TryShowExternalChatMessageAsync(
                type == ChatMessageType.Guild ? ExternalChatScope.Guild : ExternalChatScope.Alliance,
                BridgedChatSender.GetName(sender),
                RemoveMark(message, type == ChatMessageType.Guild ? 1 : 2)).ConfigureAwait(false))
        {
            return;
        }

        var safeSender = sender.Fit(MaxSenderBytes);
        var formatted = type == ChatMessageType.Gens && message.StartsWith(GensMark, StringComparison.Ordinal) ? GensMark + message : message;
        var safeMessage = formatted.Fit(MaxMessageBytes);

        await player.Connection.SendChatMessageAsync(
            type == ChatMessageType.Whisper ? ChatMessage.ChatMessageType.Whisper : ChatMessage.ChatMessageType.Normal,
            safeSender,
            safeMessage).ConfigureAwait(false);
    }

    private static string RemoveMark(string message, int length) => message.StartsWith(new string(GuildMark, length), StringComparison.Ordinal) ? message[length..] : message;
}
