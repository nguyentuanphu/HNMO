// <copyright file="DuelRoomManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Knows in which areas somebody fights a duel.</summary>
/// <param name="configuration">The stored configuration.</param>
public sealed class DuelRoomManager(GameConfiguration configuration)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<short, DuelRoom> _rooms = [];

    /// <summary>Gets the rooms in the order of the areas; <c>null</c> for a free one.</summary>
    public IReadOnlyList<DuelRoom?> Rooms
    {
        get
        {
            lock (this._lock)
            {
                return [.. this.Areas.Select(x => this._rooms.GetValueOrDefault(x.Index))];
            }
        }
    }

    private IEnumerable<DuelArea> Areas => (configuration.DuelConfiguration?.DuelAreas ?? []).OrderBy(x => x.Index);

    /// <summary>Gets the room of an area.</summary>
    /// <param name="index">The index of the area.</param>
    /// <returns>The room; <c>null</c> if nobody fights there.</returns>
    public DuelRoom? GetRoom(short index)
    {
        lock (this._lock)
        {
            return this._rooms.GetValueOrDefault(index);
        }
    }

    /// <summary>Reserves the first free area.</summary>
    /// <param name="requester">The one who asks for the duel.</param>
    /// <param name="opponent">The other player.</param>
    /// <returns>The room; <c>null</c> if all are taken.</returns>
    public ValueTask<DuelRoom?> GetFreeDuelRoomAsync(Player requester, Player opponent)
    {
        lock (this._lock)
        {
            if (configuration.DuelConfiguration is not { } settings || this.Areas.FirstOrDefault(x => !this._rooms.ContainsKey(x.Index)) is not { } area)
            {
                return new((DuelRoom?)null);
            }

            var room = new DuelRoom(this, settings, area, requester, opponent);
            this._rooms.Add(area.Index, room);
            return new(room);
        }
    }

    /// <summary>Makes an area free again.</summary>
    /// <param name="room">The room.</param>
    internal void Release(DuelRoom room)
    {
        lock (this._lock)
        {
            if (this._rooms.GetValueOrDefault(room.Index) == room)
            {
                this._rooms.Remove(room.Index);
            }
        }
    }
}
