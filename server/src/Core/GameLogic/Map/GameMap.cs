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

/// <summary>
/// A running map with everything on it.
/// </summary>
/// <param name="definition">The stored map.</param>
/// <param name="areaOfInterest">Shows the objects to the observers; by default by buckets.</param>
public class GameMap(GameMapDefinition definition, IAreaOfInterestManager? areaOfInterest = null)
{
    private readonly Lock _lock = new();
    private readonly MapObjectNumbers _numbers = new();
    private readonly ConcurrentDictionary<ushort, ILocateable> _objects = new();
    private readonly IAreaOfInterestManager _areaOfInterest = areaOfInterest ?? new BucketAreaOfInterestManager();

    /// <summary>Occurs after an object was added and shown.</summary>
    public event AsyncEventHandler<BucketItemEventArgs<ILocateable>>? ObjectAdded;

    /// <summary>Occurs after an object was removed, while it still has its number.</summary>
    public event AsyncEventHandler<BucketItemEventArgs<ILocateable>>? ObjectRemoved;

    /// <summary>Gets the stored map.</summary>
    public GameMapDefinition Definition { get; } = definition;

    /// <summary>Gets the terrain.</summary>
    public GameMapTerrain Terrain { get; } = new(definition.TerrainData);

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
    /// <returns>The task. It fails if a view failed, but the object is on the map then.</returns>
    /// <exception cref="InvalidOperationException">The object is already on this map, or there is no free number.</exception>
    public async ValueTask AddAsync(ILocateable obj)
    {
        AreaChange change;
        lock (this._lock)
        {
            if (this.GetObject(obj.Id) == obj)
            {
                throw new InvalidOperationException("The object is already on the map.");
            }

            if (obj is ISupportIdUpdate numbered)
            {
                numbered.Id = obj is MapDrop ? this._numbers.TakeForDrop() : this._numbers.TakeForObject();
                this._objects[numbered.Id] = obj;
            }

            change = this._areaOfInterest.Add(obj);
            (obj as MapDrop)?.OnAdded();
        }

        try
        {
            await change.ShowAsync().ConfigureAwait(false);
        }
        finally
        {
            (obj as MapDrop)?.StartTime();
            await this.ObjectAdded.SafeInvokeAsync(new(obj, change.Bucket)).ConfigureAwait(false);
        }
    }

    /// <summary>Removes an object. Afterwards its number is free again.</summary>
    /// <param name="obj">The object.</param>
    /// <returns><c>false</c> if it isn't on the map.</returns>
    public async ValueTask<bool> RemoveAsync(ILocateable obj)
    {
        AreaChange? change;
        var id = obj.Id;
        lock (this._lock)
        {
            change = this._areaOfInterest.Remove(obj);
            if (change is null)
            {
                return false;
            }

            this._objects.TryRemove(new(id, obj));
            (obj as MapDrop)?.OnRemoved();
        }

        try
        {
            await change.ShowAsync().ConfigureAwait(false);
        }
        finally
        {
            await this.ObjectRemoved.SafeInvokeAsync(new(obj, change.Bucket)).ConfigureAwait(false);
            this._numbers.Release(id);
            if (obj is IWorldObserver and ISupportIdUpdate observer)
            {
                observer.Id = 0;
            }
        }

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
    /// <returns><c>false</c> if the object isn't on the map.</returns>
    public ValueTask<bool> UpdatePositionAsync(ILocateable obj)
        => ShowAsync(this._areaOfInterest.Move(obj, null, MoveType.Walk, MoveNotice.Nobody));

    private static async ValueTask<bool> ShowAsync(AreaChange? change)
    {
        if (change is null)
        {
            return false;
        }

        await change.ShowAsync().ConfigureAwait(false);
        return true;
    }
}
