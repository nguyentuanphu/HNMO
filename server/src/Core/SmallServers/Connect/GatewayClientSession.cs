// <copyright file="GatewayClientSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Represents one connected client session on <see cref="ConnectServer"/>, enforcing frame bounds, request budgets, and idle disconnects.
/// </summary>
internal sealed class GatewayClientSession : ICapturedConnectionInfo, IDisposable
{
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(60);

    private readonly ConnectServer _owner;
    private readonly IConnection _connection;
    private readonly RealmGatewayDirectory _directory;
    private readonly PreAuthIpGate _preAuthGate;
    private readonly ILogger _logger;
    private readonly byte[] _inboundScratch;
    private readonly byte[] _xor3Keys;
    private readonly TimeSpan _effectiveIdleTimeout;
    private readonly Timer _idleSweepTimer;
    private readonly Action<GatewayClientSession> _onClosed;

    private byte[]? _cachedNeedsPatchPacket;
    private long _lastActivityUtcTicks;
    private int _ftpRequestCount;
    private int _serverInfoRequestCount;
    private int _serverListRequestCount;
    private int _disposed;

    public GatewayClientSession(
        ConnectServer owner,
        IConnection connection,
        RealmGatewayDirectory directory,
        PreAuthIpGate preAuthGate,
        byte[] xor3Keys,
        ILogger logger,
        Action<GatewayClientSession> onClosed)
    {
        this._owner = owner;
        this._connection = connection;
        this._directory = directory;
        this._preAuthGate = preAuthGate;
        this._xor3Keys = xor3Keys;
        this._logger = logger;
        this._onClosed = onClosed;

        this._inboundScratch = new byte[owner.Settings.MaximumReceiveSize];
        this._effectiveIdleTimeout = ResolveEffectiveIdleTimeout(owner.Settings.Timeout);
        this._lastActivityUtcTicks = DateTime.UtcNow.Ticks;

        this._connection.PacketReceived += this.HandleIncomingSequenceAsync;
        this._connection.Disconnected += this.HandleTransportDisconnectedAsync;

        var timerPeriod = ComputeIdleCheckInterval(this._effectiveIdleTimeout);
        this._idleSweepTimer = new Timer(this.CheckIdleExpiration, null, timerPeriod, timerPeriod);
    }

    public Guid Id => this._connection.Id;

    public ServerType ServerType => ServerType.ConnectServer;

    public int ServerId => this._owner.Id;

    public string ServerDescription => this._owner.Description;

    public string? AccountName => null;

    public string? CharacterName => null;

    public string? RemoteEndPoint => this._connection.EndPoint?.ToString();

    public ClientVersion ClientVersion => this._owner.ClientVersion;

    public PacketDefinitionSet DefinitionSet => PacketDefinitionSet.ConnectServer;

    public bool IsConnected => this._connection.Connected;

    public string DisplayName => this.RemoteEndPoint ?? this.Id.ToString();

    internal int FtpRequestCount => Volatile.Read(ref this._ftpRequestCount);

    internal int ServerInfoRequestCount => Volatile.Read(ref this._serverInfoRequestCount);

    internal int ServerListRequestCount => Volatile.Read(ref this._serverListRequestCount);

    internal TimeSpan EffectiveIdleTimeout => this._effectiveIdleTimeout;

    public static TimeSpan ResolveEffectiveIdleTimeout(TimeSpan configuredTimeout) =>
        configuredTimeout > TimeSpan.Zero ? configuredTimeout : DefaultIdleTimeout;

    public static TimeSpan ComputeIdleCheckInterval(TimeSpan effectiveTimeout) =>
        TimeSpan.FromMilliseconds(Math.Clamp(effectiveTimeout.TotalMilliseconds / 4.0, 50.0, 5000.0));

    public ValueTask SendHelloGreetingAsync()
    {
        return this._connection.SendAsync(() =>
        {
            var span = this._connection.Output.GetSpan(ConnectWireCodec.HelloFrameLength);
            return ConnectWireCodec.WriteHello(span);
        });
    }

    public void AddCaptureSink(IPacketCaptureSink sink) => this._connection.AddCaptureSink(sink);

    public void RemoveCaptureSink(IPacketCaptureSink sink) => this._connection.RemoveCaptureSink(sink);

    public async ValueTask DisconnectAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this._idleSweepTimer.DisposeAsync().ConfigureAwait(false);
        this._connection.PacketReceived -= this.HandleIncomingSequenceAsync;
        this._connection.Disconnected -= this.HandleTransportDisconnectedAsync;

        try
        {
            if (this._connection.Connected)
            {
                await this._connection.DisconnectAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            this._onClosed(this);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._idleSweepTimer.Dispose();
        this._connection.PacketReceived -= this.HandleIncomingSequenceAsync;
        this._connection.Disconnected -= this.HandleTransportDisconnectedAsync;
        this._onClosed(this);
        this._connection.Dispose();
    }

    internal async ValueTask HandleIncomingSequenceAsync(ReadOnlySequence<byte> sequence)
    {
        Interlocked.Exchange(ref this._lastActivityUtcTicks, DateTime.UtcNow.Ticks);

        if (sequence.Length > this._inboundScratch.Length)
        {
            // Oversized sequence closes cleanly before outer packet handler without recording a malformed strike.
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var rawCount = (int)sequence.Length;
        sequence.CopyTo(this._inboundScratch.AsSpan(0, rawCount));

        var declaredLength = rawCount >= 2 ? this._inboundScratch.AsSpan(0, rawCount).GetPacketSize() : 0;
        var packetLength = Math.Min(rawCount, declaredLength);
        if (packetLength <= 0)
        {
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        await this.DispatchFrameAsync(this._inboundScratch.AsMemory(0, packetLength)).ConfigureAwait(false);
    }

    internal async ValueTask DispatchFrameAsync(ReadOnlyMemory<byte> packetMemory)
    {
        var settings = this._owner.Settings;
        var packetLength = packetMemory.Length;

        if (packetLength < 4 || packetLength > settings.MaximumReceiveSize)
        {
            this.RecordMalformedStrike();
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var headerByte = packetMemory.Span[0];
        var headerLength = ArrayExtensions.GetPacketHeaderSize(headerByte);
        if (headerLength <= 0 || packetLength <= headerLength)
        {
            this.RecordMalformedStrike();
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var outerCode = packetMemory.Span[headerLength];
        try
        {
            switch (outerCode)
            {
                case 0x05:
                    await this.HandlePatchVersionCheckAsync(packetMemory).ConfigureAwait(false);
                    break;
                case 0xF4:
                    await this.HandleDiscoveryGroupAsync(packetMemory, headerLength).ConfigureAwait(false);
                    break;
                default:
                    this._logger.LogDebug(
                        "Unknown connect packet header={Header:X2} len={Length} code={Code:X2}.",
                        headerByte,
                        packetLength,
                        outerCode);
                    this.RecordMalformedStrike();
                    if (settings.DisconnectOnUnknownPacket)
                    {
                        await this.DisconnectAsync().ConfigureAwait(false);
                    }

                    break;
            }
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Error handling connect packet code {Code:X2} of length {Length}.", outerCode, packetLength);
            this.RecordMalformedStrike();
            await this.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask HandlePatchVersionCheckAsync(ReadOnlyMemory<byte> packet)
    {
        var settings = this._owner.Settings;
        if (this._ftpRequestCount >= settings.MaxFtpRequests)
        {
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        Interlocked.Increment(ref this._ftpRequestCount);
        if (packet.Length < 6)
        {
            this.RecordMalformedStrike();
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var comparison = ConnectWireCodec.ComparePatchVersionTriplet(
            settings.CurrentPatchVersion,
            packet.Span.Slice(3, 3));

        if (comparison > 0)
        {
            var patchByte = settings.CurrentPatchVersion.Length > 2 ? settings.CurrentPatchVersion[2] : (byte)0;
            var needsPatch = this._cachedNeedsPatchPacket
                ??= ConnectWireCodec.BuildClientNeedsPatchFrame(patchByte, settings.PatchAddress, this._xor3Keys);
            await this.SendRawFrameAsync(needsPatch).ConfigureAwait(false);
            return;
        }

        await this._connection.SendAsync(() =>
        {
            var outSpan = this._connection.Output.GetSpan(ConnectWireCodec.PatchOkayFrameLength);
            return ConnectWireCodec.WritePatchVersionOkay(outSpan);
        }).ConfigureAwait(false);
    }

    private async ValueTask HandleDiscoveryGroupAsync(ReadOnlyMemory<byte> packet, int headerLength)
    {
        var settings = this._owner.Settings;
        var subCodeIndex = headerLength + 1;
        if (packet.Length <= subCodeIndex)
        {
            this.RecordMalformedStrike();
            if (settings.DisconnectOnUnknownPacket)
            {
                await this.DisconnectAsync().ConfigureAwait(false);
            }

            return;
        }

        var subCode = packet.Span[subCodeIndex];
        switch (subCode)
        {
            case 0x02:
            case 0x06:
                await this.HandleServerListRequestAsync().ConfigureAwait(false);
                break;
            case 0x03:
                await this.HandleEndpointInfoRequestAsync(packet).ConfigureAwait(false);
                break;
            default:
                this._logger.LogDebug(
                    "Unknown F4 sub-packet header={Header:X2} len={Length} sub={SubCode:X2}.",
                    packet.Span[0],
                    packet.Length,
                    subCode);
                this.RecordMalformedStrike();
                if (settings.DisconnectOnUnknownPacket)
                {
                    await this.DisconnectAsync().ConfigureAwait(false);
                }

                break;
        }
    }

    private async ValueTask HandleServerListRequestAsync()
    {
        if (this._serverListRequestCount >= this._owner.Settings.MaxServerListRequests)
        {
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        Interlocked.Increment(ref this._serverListRequestCount);
        var serializedList = this._directory.SerializeServerList();
        await this.SendRawFrameAsync(serializedList).ConfigureAwait(false);
    }

    private async ValueTask HandleEndpointInfoRequestAsync(ReadOnlyMemory<byte> packet)
    {
        if (this._serverInfoRequestCount >= this._owner.Settings.MaxIpRequests)
        {
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        Interlocked.Increment(ref this._serverInfoRequestCount);
        if (packet.Length != 5 && packet.Length != 6)
        {
            this.RecordMalformedStrike();
            await this.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        ushort requestedServerId = packet.Length == 5
            ? packet.Span[4]
            : BinaryPrimitives.ReadUInt16LittleEndian(packet.Span.Slice(4, 2));

        var entry = this._directory.TryGetNode(requestedServerId);
        var echoAddress = this._owner.ResolveEchoAddress(
            entry?.EndPoint.Address,
            (this._connection.LocalEndPoint as IPEndPoint)?.Address,
            (this._connection.EndPoint as IPEndPoint)?.Address);

        if (entry is not null && echoAddress is not null)
        {
            var addressText = echoAddress.ToString();
            var port = (ushort)entry.EndPoint.Port;
            await this._connection.SendAsync(() =>
            {
                var outSpan = this._connection.Output.GetSpan(ConnectWireCodec.ConnectionInfoFrameLength);
                return ConnectWireCodec.WriteConnectionInfoFrame(outSpan, addressText, port);
            }).ConfigureAwait(false);
        }
        else if (this._directory.TryGetPrebuiltEndpointFrame(requestedServerId, out var cachedInfo))
        {
            await this.SendRawFrameAsync(cachedInfo).ConfigureAwait(false);
        }
        else
        {
            var fallbackList = this._directory.SerializeServerList();
            await this.SendRawFrameAsync(fallbackList).ConfigureAwait(false);
        }

        await this.SendHelloGreetingAsync().ConfigureAwait(false);
    }

    private ValueTask SendRawFrameAsync(byte[] frame)
    {
        return this._connection.SendAsync(() =>
        {
            var outSpan = this._connection.Output.GetSpan(frame.Length);
            frame.CopyTo(outSpan);
            return frame.Length;
        });
    }

    private void RecordMalformedStrike()
    {
        this._preAuthGate.RecordMalformedPacket(this._connection, this._connection.EndPoint);
    }

    private ValueTask HandleTransportDisconnectedAsync() => this.DisconnectAsync();

    private void CheckIdleExpiration(object? state)
    {
        if (Volatile.Read(ref this._disposed) != 0 || !this._connection.Connected)
        {
            return;
        }

        var lastUtc = new DateTime(Interlocked.Read(ref this._lastActivityUtcTicks), DateTimeKind.Utc);
        if (DateTime.UtcNow - lastUtc > this._effectiveIdleTimeout)
        {
            _ = Task.Run(() => this.DisconnectAsync().AsTask());
        }
    }
}
