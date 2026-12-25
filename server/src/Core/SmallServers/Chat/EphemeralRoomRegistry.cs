// <copyright file="EphemeralRoomRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

/// <summary>
/// Allocates and recycles chat room identifiers in the range <c>0..65534</c> (excluding <see cref="ushort.MaxValue"/>).
/// </summary>
internal sealed class EphemeralRoomRegistry
{
    public const int TotalUsableRoomIds = ushort.MaxValue;

    private readonly ILoggerFactory _loggerFactory;
    private readonly Func<DateTime> _localClock;
    private readonly ConcurrentBag<ushort> _availableRoomIds = [];
    private readonly ConcurrentDictionary<ushort, HostedChatChannel> _openChannels = new();

    public EphemeralRoomRegistry(ILoggerFactory loggerFactory, Func<DateTime>? localClock = null, int poolCapacity = TotalUsableRoomIds)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentOutOfRangeException.ThrowIfLessThan(poolCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(poolCapacity, TotalUsableRoomIds);

        this._loggerFactory = loggerFactory;
        this._localClock = localClock ?? (static () => DateTime.Now);

        for (var id = 0; id < poolCapacity; id++)
        {
            this._availableRoomIds.Add((ushort)id);
        }
    }

    public ICollection<HostedChatChannel> OpenChannels => this._openChannels.Values;

    public ushort OpenNewChannel()
    {
        if (!this._availableRoomIds.TryTake(out var roomId))
        {
            throw new InvalidOperationException("No free chat room identifiers are available.");
        }

        var channel = new HostedChatChannel(
            roomId,
            this._loggerFactory.CreateLogger<HostedChatChannel>(),
            this.RecycleClosedChannel,
            this._localClock);

        if (!this._openChannels.TryAdd(roomId, channel))
        {
            this._availableRoomIds.Add(roomId);
            throw new InvalidOperationException($"Chat room {roomId} is already active.");
        }

        return roomId;
    }

    public HostedChatChannel? TryGetChannel(ushort roomId)
    {
        this._openChannels.TryGetValue(roomId, out var channel);
        return channel;
    }

    private void RecycleClosedChannel(ushort roomId)
    {
        if (this._openChannels.TryRemove(roomId, out _))
        {
            this._availableRoomIds.Add(roomId);
        }
    }
}
