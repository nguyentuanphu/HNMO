// <copyright file="ConnectionManager.ChatServer.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Client.Library;

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Network;
using HNMO.Network.Packets.ChatServer;
using HNMO.Network.Xor;

/// <summary>
/// Extension methods to start writing messages of this namespace on a <see cref="IConnection"/>.
/// </summary>
public partial class ConnectionManager
{
    private const int TokenOffset = 6;
    private const int MessageOffset = 5;

    private static readonly Xor3Encryptor TokenEncryptor = new(TokenOffset);
    private static readonly Xor3Encryptor MessageEncryptor = new(MessageOffset);

    /// <summary>
    /// Sends a <see cref="Authenticate" /> to this connection.
    /// </summary>
    /// <param name="handle">The handle of the connection.</param>
    /// <param name="roomId">The room id.</param>
    /// <param name="token">The token to authenticate the client.</param>
    /// <remarks>
    /// Is sent by the client when: This packet is sent by the client after it connected to the server, to authenticate itself.
    /// Causes reaction on server side: The server will check the token. If it's correct, the client gets added to the requested chat room.
    /// </remarks>
    [UnmanagedCallersOnly(EntryPoint = "ConnectionManager_SendAuthenticateExt")]
    public static void SendAuthenticateExt(int handle, ushort @roomId, uint token)
    {
        if (!Connections.TryGetValue(handle, out var connection))
        {
            return;
        }

        try
        {
            connection.CreateAndSend(pipeWriter =>
            {
                var length = AuthenticateRef.Length;
                var span = pipeWriter.GetSpan(length)[..length];
                span.Clear();
                var packet = new AuthenticateRef(span);
                packet.RoomId = @roomId;

                packet.Token.Clear();
                var tokenString = token.ToString(CultureInfo.InvariantCulture);
                Encoding.UTF8.GetBytes(tokenString, packet.Token);
                TokenEncryptor.Encrypt(packet);

                return length;
            });
        }
        catch (Exception ex)
        {
            ManagedLog.Write(ManagedLog.Level.Error, $"NET: SendAuthenticateExt failed, handle={handle}: {ex}");
        }
    }

    /// <summary>
    /// Sends a <see cref="ChatMessage" /> to this connection.
    /// </summary>
    /// <param name="handle">The handle of the connection.</param>
    /// <param name="senderIndex">The sender index.</param>
    /// <param name="message">The message. It's "encrypted" with the 3-byte XOR key (FC CF AB).</param>
    /// <remarks>
    /// Is sent by the server when: This packet is sent by the server after another chat client sent a message to the current chat room.
    /// Causes reaction on client side: The client will show the message.
    /// </remarks>
    [UnmanagedCallersOnly(EntryPoint = "ConnectionManager_SendChatMessageExt")]
    public static void SendChatMessageExt(int handle, byte @senderIndex, IntPtr @message)
    {
        if (!Connections.TryGetValue(handle, out var connection))
        {
            return;
        }

        try
        {
            connection.CreateAndSend(pipeWriter =>
            {
                var messageString = NativeInterop.PtrToWideString(@message) ?? string.Empty;
                Span<byte> utf8Buffer = stackalloc byte[byte.MaxValue];
                var totalBytes = Encoding.UTF8.GetByteCount(messageString);
                if (totalBytes <= byte.MaxValue)
                {
                    Encoding.UTF8.GetBytes(messageString, utf8Buffer);
                }
                else
                {
                    // Encode as many complete UTF-16 scalar units as fit cleanly within 255 UTF-8 bytes.
                    var charCount = messageString.Length;
                    var written = 0;
                    var i = 0;
                    while (i < charCount)
                    {
                        var runeLen = char.IsHighSurrogate(messageString[i]) && i + 1 < charCount && char.IsLowSurrogate(messageString[i + 1]) ? 2 : 1;
                        var runeBytes = Encoding.UTF8.GetByteCount(messageString.AsSpan(i, runeLen));
                        if (written + runeBytes > byte.MaxValue)
                        {
                            break;
                        }

                        written += Encoding.UTF8.GetBytes(messageString.AsSpan(i, runeLen), utf8Buffer.Slice(written));
                        i += runeLen;
                    }

                    totalBytes = written;
                }

                var length = ChatMessageRef.GetRequiredSize(totalBytes);
                var packet = new ChatMessageRef(pipeWriter.GetSpan(length)[..length]);
                packet.SenderIndex = @senderIndex;
                packet.MessageLength = (byte)totalBytes;
                utf8Buffer[..totalBytes].CopyTo(packet.Message);
                MessageEncryptor.Encrypt(packet);

                return length;
            });
        }
        catch (Exception ex)
        {
            ManagedLog.Write(ManagedLog.Level.Error, $"NET: SendChatMessageExt failed, handle={handle}: {ex}");
        }
    }
}