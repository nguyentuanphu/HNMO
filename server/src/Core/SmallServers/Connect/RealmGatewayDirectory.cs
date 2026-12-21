// <copyright file="RealmGatewayDirectory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Maintains the sorted game-server list, cached serialized list buffer, and prebuilt endpoint packets for a <see cref="ConnectServer"/>.
/// </summary>
internal sealed class RealmGatewayDirectory
{
    private readonly bool _useSeasonZeroLayout;
    private readonly Lock _syncGate = new();
    private readonly List<RegisteredRealmNode> _sortedNodes = [];
    private readonly ConcurrentDictionary<ushort, byte[]> _prebuiltEndpointFrames = new();
    private Func<int>? _capOverrideProvider;
    private byte[]? _cachedListPacket;

    public RealmGatewayDirectory(byte clientSeason)
    {
        this._useSeasonZeroLayout = clientSeason == 0;
    }

    public Func<int>? CapOverrideProvider
    {
        get => this._capOverrideProvider;
        set
        {
            this._capOverrideProvider = value;
            this.RefreshAllLoads();
        }
    }

    public bool HasCachedListPacket
    {
        get
        {
            lock (this._syncGate)
            {
                return this._cachedListPacket is not null;
            }
        }
    }

    public IReadOnlyList<IGameServerEntry> SnapshotEntries()
    {
        lock (this._syncGate)
        {
            return [.. this._sortedNodes];
        }
    }

    public void RegisterOrUpdate(ServerInfo serverInfo, IPEndPoint publicEndPoint)
    {
        ArgumentNullException.ThrowIfNull(serverInfo);
        ArgumentNullException.ThrowIfNull(publicEndPoint);

        var endpointFrame = ConnectWireCodec.BuildConnectionInfoFrame(
            publicEndPoint.Address.ToString(),
            (ushort)publicEndPoint.Port);

        lock (this._syncGate)
        {
            var existingIdx = this.FindIndexByIdLocked(serverInfo.Id);
            if (existingIdx >= 0)
            {
                var existing = this._sortedNodes[existingIdx];
                existing.MaximumConnections = serverInfo.MaximumConnections;
                existing.EndPoint = publicEndPoint;
                existing.CurrentConnections = serverInfo.CurrentConnections;
                this.UpdateSingleNodeLoadLocked(existing);
                this._prebuiltEndpointFrames[serverInfo.Id] = endpointFrame;
                return;
            }

            // Clean up any stale prebuilt frame if present before inserting a fresh entry.
            this._prebuiltEndpointFrames.TryRemove(serverInfo.Id, out _);

            var added = new RegisteredRealmNode(
                serverInfo.Id,
                publicEndPoint,
                serverInfo.CurrentConnections,
                serverInfo.MaximumConnections);
            added.ServerLoadPercentage = ConnectWireCodec.ComputeLoadPercentage(
                added.CurrentConnections,
                added.MaximumConnections,
                this._capOverrideProvider);

            this._sortedNodes.Add(added);
            this._sortedNodes.Sort(EntryIdComparer.Instance);
            this._cachedListPacket = null;
            this._prebuiltEndpointFrames[serverInfo.Id] = endpointFrame;
        }
    }

    public void Unregister(ushort serverId)
    {
        lock (this._syncGate)
        {
            this._prebuiltEndpointFrames.TryRemove(serverId, out _);
            var idx = this.FindIndexByIdLocked(serverId);
            if (idx >= 0)
            {
                this._sortedNodes.RemoveAt(idx);
                this._cachedListPacket = null;
            }
        }
    }

    public void UpdateConnections(ushort serverId, int currentConnections)
    {
        lock (this._syncGate)
        {
            var idx = this.FindIndexByIdLocked(serverId);
            if (idx < 0)
            {
                return;
            }

            var node = this._sortedNodes[idx];
            node.CurrentConnections = currentConnections;
            this.UpdateSingleNodeLoadLocked(node);
        }
    }

    public void RefreshAllLoads()
    {
        lock (this._syncGate)
        {
            foreach (var node in this._sortedNodes)
            {
                this.UpdateSingleNodeLoadLocked(node);
            }
        }
    }

    public IGameServerEntry? TryGetNode(ushort serverId)
    {
        lock (this._syncGate)
        {
            var idx = this.FindIndexByIdLocked(serverId);
            return idx >= 0 ? this._sortedNodes[idx] : null;
        }
    }

    public bool TryGetPrebuiltEndpointFrame(ushort serverId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out byte[]? frame) =>
        this._prebuiltEndpointFrames.TryGetValue(serverId, out frame);

    public byte[] SerializeServerList()
    {
        lock (this._syncGate)
        {
            if (this._cachedListPacket is { } cached)
            {
                return cached;
            }

            var built = this._useSeasonZeroLayout
                ? this.BuildLegacySeasonZeroListLocked()
                : this.BuildModernSeasonListLocked();
            this._cachedListPacket = built;
            return built;
        }
    }

    private int FindIndexByIdLocked(ushort serverId)
    {
        for (var i = 0; i < this._sortedNodes.Count; i++)
        {
            if (this._sortedNodes[i].ServerId == serverId)
            {
                return i;
            }
        }

        return -1;
    }

    private void UpdateSingleNodeLoadLocked(RegisteredRealmNode node)
    {
        var updatedLoad = ConnectWireCodec.ComputeLoadPercentage(
            node.CurrentConnections,
            node.MaximumConnections,
            this._capOverrideProvider);
        if (node.ServerLoadPercentage == updatedLoad)
        {
            return;
        }

        node.ServerLoadPercentage = updatedLoad;
        if (this._cachedListPacket is { } cache
            && node.LoadPacketOffset >= 0
            && node.LoadPacketOffset < cache.Length)
        {
            cache[node.LoadPacketOffset] = updatedLoad;
        }
    }

    private byte[] BuildLegacySeasonZeroListLocked()
    {
        var count = this._sortedNodes.Count;
        var packetLength = 6 + (2 * count);
        var buffer = new byte[packetLength];
        buffer[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1, 2), (ushort)packetLength);
        buffer[3] = 0xF4;
        buffer[4] = 0x02;
        buffer[5] = unchecked((byte)count);

        for (var i = 0; i < count; i++)
        {
            var item = this._sortedNodes[i];
            var entryOffset = 6 + (2 * i);
            buffer[entryOffset] = unchecked((byte)item.ServerId);
            buffer[entryOffset + 1] = item.ServerLoadPercentage;
            item.LoadPacketOffset = entryOffset + 1;
        }

        return buffer;
    }

    private byte[] BuildModernSeasonListLocked()
    {
        var count = this._sortedNodes.Count;
        var packetLength = 7 + (4 * count);
        var buffer = new byte[packetLength];
        buffer[0] = 0xC2;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1, 2), (ushort)packetLength);
        buffer[3] = 0xF4;
        buffer[4] = 0x06;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(5, 2), (ushort)count);

        for (var i = 0; i < count; i++)
        {
            var item = this._sortedNodes[i];
            var entryOffset = 7 + (4 * i);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(entryOffset, 2), item.ServerId);
            buffer[entryOffset + 2] = item.ServerLoadPercentage;
            buffer[entryOffset + 3] = 0x00;
            item.LoadPacketOffset = entryOffset + 2;
        }

        return buffer;
    }

    internal sealed class EntryIdComparer : IComparer<IGameServerEntry>
    {
        public static EntryIdComparer Instance { get; } = new();

        public int Compare(IGameServerEntry? x, IGameServerEntry? y)
        {
            if (x is null)
            {
                return int.MinValue;
            }

            if (y is null)
            {
                return 1;
            }

            return x.ServerId.CompareTo(y.ServerId);
        }
    }

    private sealed class RegisteredRealmNode(
        ushort serverId,
        IPEndPoint endPoint,
        int currentConnections,
        int maximumConnections) : IGameServerEntry
    {
        public ushort ServerId { get; } = serverId;

        public IPEndPoint EndPoint { get; set; } = endPoint;

        public int CurrentConnections { get; set; } = currentConnections;

        public int MaximumConnections { get; set; } = maximumConnections;

        public byte ServerLoadPercentage { get; set; }

        public int LoadPacketOffset { get; set; } = -1;
    }
}
