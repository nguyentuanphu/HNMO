// <copyright file="HnmoPingEchoHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles lightweight round-trip ping echo requests (<c>F5 86</c>) across all four realms so both
/// desktop and web clients display live measured RTT without faking latency.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoPingEchoHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoPingEchoHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D1F4A820-6B3C-4E19-9A55-2F8C1E74F586")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoPingEchoHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request and server-to-client echo subcode (<c>F5 86</c>).</summary>
    public const byte SubCode = 0x86;

    /// <summary>Total wire length: C2 + len(2) + group(1) + subcode(1) + uint64 nonce(8).</summary>
    public const int PacketLength = 13;

    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 4, perSecond: 1.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        if (!RateLimiter.TryTake(player))
        {
            return;
        }

        var span = packet.Span;
        if (!IsValidPingPacket(span))
        {
            return;
        }

        var echo = new byte[PacketLength];
        echo[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(echo.AsSpan(1, 2), PacketLength);
        echo[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
        echo[4] = SubCode;
        span.Slice(5, 8).CopyTo(echo.AsSpan(5, 8));

        try
        {
            using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
            {
                await connection.Output.WriteAsync(echo).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore disconnected sockets.
        }
    }

    /// <summary>
    /// Validates that a raw ping echo request has the exact wire length, a matching C2 big-endian header length,
    /// and the <c>F5 86</c> group/subcode.
    /// </summary>
    internal static bool IsValidPingPacket(ReadOnlySpan<byte> span)
    {
        if (span.Length != PacketLength)
        {
            return false;
        }

        return span[0] == 0xC2
            && BinaryPrimitives.ReadUInt16BigEndian(span.Slice(1, 2)) == PacketLength
            && span[3] == ChatCommandGroupHandlerPlugIn.GroupKey
            && span[4] == SubCode;
    }
}
