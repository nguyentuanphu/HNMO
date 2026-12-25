// <copyright file="MessengerSocketPeer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Concrete <see cref="IChatClient"/> implementation handling chat wire serialization, authentication framing, and message relaying.
/// </summary>
internal sealed class MessengerSocketPeer : IChatClient, ICapturedConnectionInfo
{
    public const int MaxMessageLength = byte.MaxValue - 5;

    private const int ParticipantDeltaPacketSize = 15;
    private const int RosterHeaderSize = 8;
    private const int RosterEntryStride = 11;
    private const int FixedNicknameBytes = 10;

    private readonly ChatServer _server;
    private readonly EphemeralRoomRegistry _roomRegistry;
    private readonly ILogger _logger;
    private readonly byte[] _xor3Keys;
    private readonly Func<DateTime> _localClock;
    private readonly Guid _connectionId;
    private readonly string? _remoteEndpointLabel;

    private IConnection? _activeConnection;
    private HostedChatChannel? _joinedChannel;

    public MessengerSocketPeer(
        ChatServer server,
        IConnection connection,
        EphemeralRoomRegistry roomRegistry,
        byte[] xor3Keys,
        ILogger logger,
        Func<DateTime>? localClock = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(roomRegistry);
        ArgumentNullException.ThrowIfNull(xor3Keys);
        ArgumentNullException.ThrowIfNull(logger);

        this._server = server;
        this._activeConnection = connection;
        this._roomRegistry = roomRegistry;
        this._xor3Keys = xor3Keys;
        this._logger = logger;
        this._localClock = localClock ?? (static () => DateTime.Now);
        this._connectionId = connection.Id;
        this._remoteEndpointLabel = connection.EndPoint?.ToString();
        this.LastActivity = this._localClock();

        connection.PacketReceived += this.HandlePacketSequenceAsync;
        connection.Disconnected += this.OnSocketDisconnectedAsync;
    }

    public event EventHandler? Disconnected;

    public byte Index { get; set; }

    public string? Nickname { get; set; }

    public DateTime LastActivity { get; private set; }

    public Guid Id => this._connectionId;

    public ServerType ServerType => ServerType.ChatServer;

    public int ServerId => this._server.Id;

    public string ServerDescription => this._server.Description;

    public string? AccountName => null;

    public string? CharacterName => this.Nickname;

    public string? RemoteEndPoint => this._remoteEndpointLabel;

    public ClientVersion ClientVersion => default;

    public PacketDefinitionSet DefinitionSet => PacketDefinitionSet.ChatServer;

    public bool IsConnected => Volatile.Read(ref this._activeConnection)?.Connected ?? false;

    public string DisplayName => this.Nickname ?? this._remoteEndpointLabel ?? this._connectionId.ToString();

    public ValueTask SendMessageAsync(byte senderId, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var encodedByteCount = Encoding.UTF8.GetByteCount(message);
        if (encodedByteCount > MaxMessageLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(message),
                encodedByteCount,
                $"UTF-8 chat message byte length must not exceed {MaxMessageLength}.");
        }

        var connection = Volatile.Read(ref this._activeConnection);
        if (connection is null)
        {
            return ValueTask.CompletedTask;
        }

        var packetLength = 5 + encodedByteCount;
        return connection.SendAsync(() =>
        {
            var span = connection.Output.GetSpan(packetLength).Slice(0, packetLength);
            span[0] = 0xC1;
            span[1] = (byte)packetLength;
            span[2] = 0x04;
            span[3] = senderId;
            span[4] = (byte)encodedByteCount;

            if (encodedByteCount > 0)
            {
                var payload = span.Slice(5, encodedByteCount);
                Encoding.UTF8.GetBytes(message, payload);
                ApplyXor3InPlace(payload, this._xor3Keys);
            }

            return packetLength;
        });
    }

    public ValueTask SendChatRoomClientListAsync(IReadOnlyCollection<IChatClient> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        var connection = Volatile.Read(ref this._activeConnection);
        if (connection is null)
        {
            return ValueTask.CompletedTask;
        }

        var snapshot = clients.ToArray();
        var totalSize = RosterHeaderSize + (RosterEntryStride * snapshot.Length);
        return connection.SendAsync(() =>
        {
            var span = connection.Output.GetSpan(totalSize).Slice(0, totalSize);
            span.Clear();
            span[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(span.Slice(1, 2), (ushort)totalSize);
            span[3] = 0x02;
            span[6] = unchecked((byte)snapshot.Length);

            for (var i = 0; i < snapshot.Length; i++)
            {
                var entryOffset = RosterHeaderSize + (RosterEntryStride * i);
                span[entryOffset] = snapshot[i].Index;
                WriteTruncatedUtf8String(span.Slice(entryOffset + 1, FixedNicknameBytes), snapshot[i].Nickname);
            }

            return totalSize;
        });
    }

    public ValueTask SendChatRoomClientUpdateAsync(
        byte updatedClientId,
        string updatedClientName,
        ChatRoomClientUpdateType updateType)
    {
        var connection = Volatile.Read(ref this._activeConnection);
        if (connection is null)
        {
            return ValueTask.CompletedTask;
        }

        return connection.SendAsync(() =>
        {
            var span = connection.Output.GetSpan(ParticipantDeltaPacketSize).Slice(0, ParticipantDeltaPacketSize);
            span.Clear();
            span[0] = 0xC1;
            span[1] = ParticipantDeltaPacketSize;
            span[2] = 0x01;
            span[3] = (byte)updateType;
            span[4] = updatedClientId;
            WriteTruncatedUtf8String(span.Slice(5, FixedNicknameBytes), updatedClientName);
            return ParticipantDeltaPacketSize;
        });
    }

    public async ValueTask LogOffAsync()
    {
        var connection = Interlocked.Exchange(ref this._activeConnection, null);
        if (connection is null)
        {
            return;
        }

        connection.PacketReceived -= this.HandlePacketSequenceAsync;
        connection.Disconnected -= this.OnSocketDisconnectedAsync;

        var channel = Interlocked.Exchange(ref this._joinedChannel, null);
        if (channel is not null)
        {
            await channel.RemoveParticipantAsync(this).ConfigureAwait(false);
        }

        if (connection.Connected)
        {
            await connection.DisconnectAsync().ConfigureAwait(false);
        }

        connection.Dispose();

        var disconnectedHandlers = Interlocked.Exchange(ref this.Disconnected, null);
        disconnectedHandlers?.Invoke(this, EventArgs.Empty);
    }

    public void AddCaptureSink(IPacketCaptureSink sink) =>
        Volatile.Read(ref this._activeConnection)?.AddCaptureSink(sink);

    public void RemoveCaptureSink(IPacketCaptureSink sink) =>
        Volatile.Read(ref this._activeConnection)?.RemoveCaptureSink(sink);

    public ValueTask DisconnectAsync() => this.LogOffAsync();

    internal async ValueTask HandlePacketSequenceAsync(ReadOnlySequence<byte> sequence)
    {
        if (sequence.Length is < 3 or > byte.MaxValue)
        {
            this._logger.LogWarning(
                "Disconnecting chat client {ConnectionId}: invalid frame length {Length}.",
                this._connectionId,
                sequence.Length);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        var packetLength = (int)sequence.Length;
        var frameBuffer = ArrayPool<byte>.Shared.Rent(packetLength);
        try
        {
            sequence.CopyTo(frameBuffer.AsSpan(0, packetLength));
            await this.ProcessFrameAsync(frameBuffer.AsMemory(0, packetLength)).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(frameBuffer, clearArray: true);
        }
    }

    internal async ValueTask ProcessFrameAsync(ReadOnlyMemory<byte> frame)
    {
        if (frame.Length is < 3 or > byte.MaxValue)
        {
            this._logger.LogWarning(
                "Disconnecting chat client {ConnectionId}: invalid frame length {Length}.",
                this._connectionId,
                frame.Length);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        var span = frame.Span;
        if (span[0] != 0xC1)
        {
            // Non-C1 frames are ignored without updating LastActivity or disconnecting.
            return;
        }

        this.LastActivity = this._localClock();

        var packetCode = span[2];
        switch (packetCode)
        {
            case 0x00:
                await this.HandleAuthenticatePacketAsync(frame).ConfigureAwait(false);
                break;
            case 0x01:
            case 0x02:
            case 0x03:
            case 0x05:
                break;
            case 0x04:
                await this.HandleChatMessagePacketAsync(frame).ConfigureAwait(false);
                break;
            default:
                this._logger.LogError(
                    "Disconnecting chat client {ConnectionId}: unknown packet code {PacketCode:X2}.",
                    this._connectionId,
                    packetCode);
                await this.LogOffAsync().ConfigureAwait(false);
                break;
        }
    }

    private static void ApplyXor3InPlace(Span<byte> payload, ReadOnlySpan<byte> xor3Keys)
    {
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] ^= xor3Keys[i % 3];
        }
    }

    private static string DecodeNullTerminatedUtf8(ReadOnlySpan<byte> bytes)
    {
        var nulIndex = bytes.IndexOf((byte)0);
        var slice = nulIndex >= 0 ? bytes.Slice(0, nulIndex) : bytes;
        return slice.IsEmpty ? string.Empty : Encoding.UTF8.GetString(slice);
    }

    private static void WriteTruncatedUtf8String(Span<byte> destination, string? value)
    {
        destination.Clear();
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        bytes.AsSpan(0, Math.Min(bytes.Length, destination.Length)).CopyTo(destination);
    }

    private async ValueTask HandleAuthenticatePacketAsync(ReadOnlyMemory<byte> packet)
    {
        if (Volatile.Read(ref this._joinedChannel) is not null)
        {
            this._logger.LogWarning("Disconnecting chat client {ConnectionId}: re-authentication attempt rejected.", this._connectionId);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        if (packet.Length < 6)
        {
            this._logger.LogWarning("Disconnecting chat client {ConnectionId}: truncated authentication frame.", this._connectionId);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        // Byte 3 is an unused C1HeaderWithSubCode subcode byte and is intentionally ignored.
        var roomId = BinaryPrimitives.ReadUInt16LittleEndian(packet.Span.Slice(4, 2));
        var channel = this._roomRegistry.TryGetChannel(roomId);
        if (channel is null)
        {
            this._logger.LogWarning(
                "Disconnecting chat client {ConnectionId}: requested chat room {RoomId} does not exist.",
                this._connectionId,
                roomId);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        var rawTokenSliceLength = Math.Min(HostedChatChannel.MaxDecimalTokenBytes, packet.Length - 6);
        Span<byte> decryptedTokenBytes = stackalloc byte[HostedChatChannel.MaxDecimalTokenBytes];
        decryptedTokenBytes.Clear();
        packet.Span.Slice(6, rawTokenSliceLength).CopyTo(decryptedTokenBytes);
        ApplyXor3InPlace(decryptedTokenBytes.Slice(0, rawTokenSliceLength), this._xor3Keys);

        string candidateToken;
        try
        {
            candidateToken = DecodeNullTerminatedUtf8(decryptedTokenBytes.Slice(0, rawTokenSliceLength));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decryptedTokenBytes);
        }

        if (!uint.TryParse(candidateToken, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            this._logger.LogWarning(
                "Disconnecting chat client {ConnectionId}: non-numeric authentication ticket for room {RoomId}.",
                this._connectionId,
                roomId);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        bool joined;
        try
        {
            joined = await channel.TryJoinAsync(this, candidateToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            joined = false;
        }

        if (!joined)
        {
            this._logger.LogWarning(
                "Disconnecting chat client {ConnectionId}: authentication failed for room {RoomId}.",
                this._connectionId,
                roomId);
            await this.LogOffAsync().ConfigureAwait(false);
            return;
        }

        Volatile.Write(ref this._joinedChannel, channel);
    }

    private async ValueTask HandleChatMessagePacketAsync(ReadOnlyMemory<byte> packet)
    {
        var channel = Volatile.Read(ref this._joinedChannel);
        if (channel is null || packet.Length <= 4)
        {
            return;
        }

        var declaredByteCount = packet.Span[4];
        if (declaredByteCount + 5 > packet.Length)
        {
            return;
        }

        string decodedMessage;
        if (declaredByteCount == 0)
        {
            decodedMessage = string.Empty;
        }
        else
        {
            Span<byte> messageBytes = stackalloc byte[MaxMessageLength];
            var clampedSlice = messageBytes.Slice(0, declaredByteCount);
            packet.Span.Slice(5, declaredByteCount).CopyTo(clampedSlice);
            ApplyXor3InPlace(clampedSlice, this._xor3Keys);
            decodedMessage = DecodeNullTerminatedUtf8(clampedSlice);
        }

        await channel.BroadcastMessageAsync(this.Index, decodedMessage).ConfigureAwait(false);
    }

    private ValueTask OnSocketDisconnectedAsync() => this.LogOffAsync();
}
