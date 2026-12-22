// <copyright file="GameMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// A running map with everything on it.
/// </summary>
/// <param name="definition">The stored map.</param>
/// <param name="areaOfInterest">Shows the objects to the observers; by default by buckets.</param>
/// <param name="logger">The log for errors which nobody else gets.</param>
public class GameMap(GameMapDefinition definition, IAreaOfInterestManager? areaOfInterest = null, ILogger? logger = null)
{
    private readonly Lock _lock = new();
    private readonly WorkQueue _events = new();
    private readonly MapObjectNumbers _numbers = new();
    private readonly ConcurrentDictionary<ushort, ILocateable> _objects = new();
    private readonly IAreaOfInterestManager _areaOfInterest = areaOfInterest ?? new BucketAreaOfInterestManager();

    /// <summary>Occurs after an object was added. The events of a map come one after the other.</summary>
    /// <remarks>Unconfirmed: whether it comes before or after the views.</remarks>
    public event AsyncEventHandler<BucketItemEventArgs<ILocateable>>? ObjectAdded;

    /// <summary>Occurs after an object was removed. Its number may already be in use again.</summary>
    public event AsyncEventHandler<BucketItemEventArgs<ILocateable>>? ObjectRemoved;

    /// <summary>Gets the stored map.</summary>
    public GameMapDefinition Definition { get; } = definition;

    /// <summary>Gets the terrain.</summary>
    public GameMapTerrain Terrain { get; } = new(definition.TerrainData);

    /// <summary>Gets the log for errors which nobody else gets.</summary>
    internal ILogger Logger { get; } = logger ?? NullLogger.Instance;

    /// <summary>Gets an object by its number.</summary>
    /// <param name="id">The number.</param>
    /// <returns>The object; <c>null</c> if there is none.</returns>
    public ILocateable? GetObject(ushort id) => this._objects.GetValueOrDefault(id);

    /// <summary>Gets something which lies on the ground.</summary>
    /// <param name="id">The number.</param>
    /// <returns>The drop; <c>null</c> if there is none.</returns>
    public MapDrop? GetDrop(ushort id) => this.GetObject(id) as MapDrop;

    /// <summary>Adds an object at its position. It gets a number if it takes one.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The task. It fails if a plug-in failed, but the object is on the map then.</returns>
    /// <exception cref="InvalidOperationException">The object is already on a map, a drop was there before, or there is no free number.</exception>
    public async ValueTask AddAsync(ILocateable obj)
    {
        AreaChange change;
        TaskCompletionSource told;
        lock (this._lock)
        {
            if (this.GetObject(obj.Id) == obj || obj is MapDrop { IsNew: false })
            {
                throw new InvalidOperationException("The object is already on the map, or it was there before.");
            }

            change = this.Place(obj);
            (obj as MapDrop)?.OnAdded();
            told = this.TellPlugIns(() => this.ObjectAdded, obj, change);
        }

        (obj as MapDrop)?.StartTime();
        await change.ShowAsync().ConfigureAwait(false);
        this._events.Start();
        await WorkQueue.WaitAsync(told).ConfigureAwait(false);
    }

    /// <summary>Removes an object. Its number is free again at once.</summary>
    /// <param name="obj">The object.</param>
    /// <returns><c>false</c> if it isn't on the map.</returns>
    public async ValueTask<bool> RemoveAsync(ILocateable obj)
    {
        AreaChange? change;
        TaskCompletionSource told;
        lock (this._lock)
        {
            change = this._areaOfInterest.Remove(obj);
            if (change is null)
            {
                return false;
            }

            told = this.TellPlugIns(() => this.ObjectRemoved, obj, change);
            this._objects.TryRemove(new(obj.Id, obj));
            this._numbers.Release(obj.Id);
            (obj as MapDrop)?.OnRemoved();
            if (obj is IWorldObserver and ISupportIdUpdate observer)
            {
                observer.Id = 0;
            }
        }

        await change.ShowAsync().ConfigureAwait(false);
        this._events.Start();
        await WorkQueue.WaitAsync(told).ConfigureAwait(false);
        return true;
    }

    /// <summary>Moves an object and shows it.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="target">The new position.</param>
    /// <param name="moveType">How it moves.</param>
    /// <param name="notice">Who is told about the move.</param>
    /// <returns><c>false</c> if the object isn't on the map. Its position stays then.</returns>
    public ValueTask<bool> MoveAsync(ILocateable obj, Point target, MoveType moveType, MoveNotice notice = MoveNotice.Everybody)
        => ShowAsync(this._areaOfInterest.Move(obj, target, moveType, notice));

    /// <summary>Looks who sees an object after a step of its walk has already changed the position.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="notice">Who is told that it walks. Not every step is told, so by default nobody.</param>
    /// <returns><c>false</c> if the object isn't on the map.</returns>
    public ValueTask<bool> UpdatePositionAsync(ILocateable obj, MoveNotice notice = MoveNotice.Nobody)
        => ShowAsync(this._areaOfInterest.Move(obj, null, MoveType.Walk, notice));

    private static async ValueTask<bool> ShowAsync(AreaChange? change)
    {
        if (change is null)
        {
            return false;
        }

        await change.ShowAsync().ConfigureAwait(false);
        return true;
    }

    private AreaChange Place(ILocateable obj)
    {
        if (obj is not ISupportIdUpdate numbered)
        {
            return this._areaOfInterest.Add(obj);
        }

        var oldNumber = obj.Id;
        numbered.Id = obj is MapDrop ? this._numbers.TakeForDrop() : this._numbers.TakeForObject();
        try
        {
            var change = this._areaOfInterest.Add(obj);
            this._objects[numbered.Id] = obj;
            return change;
        }
        catch
        {
            this._numbers.Release(numbered.Id);
            numbered.Id = oldNumber;
            throw;
        }
    }

    private TaskCompletionSource TellPlugIns(Func<AsyncEventHandler<BucketItemEventArgs<ILocateable>>?> getEvent, ILocateable obj, AreaChange change)
    {
        var args = new BucketItemEventArgs<ILocateable>(obj, change.Bucket, obj.Id);
        return this._events.Add(() => getEvent().SafeInvokeAsync(args));
    }
}
