// <copyright file="GameMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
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
    private readonly MapObjectNumbers _numbers = new();
    private readonly ConcurrentDictionary<ushort, ILocateable> _objects = new();
    private readonly IAreaOfInterestManager _areaOfInterest = areaOfInterest ?? new BucketAreaOfInterestManager();

    /// <summary>Occurs after an object was added. The events of one object come one after the other.</summary>
    /// <remarks>Unconfirmed: whether it comes before or after the views.</remarks>
    public event AsyncEventHandler<BucketItemEventArgs<ILocateable>>? ObjectAdded;

    /// <summary>Occurs after an object was removed. Its number may already be in use again.</summary>
    /// <remarks>Events of different objects can come at the same time, so tell them apart by the object, not by the number.</remarks>
    public event AsyncEventHandler<BucketItemEventArgs<ILocateable>>? ObjectRemoved;

    /// <summary>Gets the stored map.</summary>
    public GameMapDefinition Definition { get; } = definition;

    /// <summary>Gets the terrain.</summary>
    public GameMapTerrain Terrain { get; } = new(definition.TerrainData);

    /// <summary>Gets the log for errors which nobody else gets.</summary>
    internal ILogger Logger { get; } = logger ?? NullLogger.Instance;

    /// <summary>Gets or sets who is told about the deaths of monsters, if the map belongs to an event.</summary>
    internal IDeathObserver? DeathObserver { get; set; }

    /// <summary>Gets or sets those who are always there, if they follow changes of the configuration.</summary>
    internal IDisposable? Population { get; set; }

    /// <summary>Gets or sets the running game to which it belongs.</summary>
    internal IGameContext? GameContext { get; set; }

    /// <summary>Gets an object by its number.</summary>
    /// <param name="id">The number.</param>
    /// <returns>The object; <c>null</c> if there is none.</returns>
    public ILocateable? GetObject(ushort id) => this._objects.GetValueOrDefault(id);

    /// <summary>Gets everything which is on the map at this moment.</summary>
    /// <returns>The objects.</returns>
    public IReadOnlyList<ILocateable> GetObjects() => [.. this._objects.Values];

    /// <summary>Gets something which lies on the ground.</summary>
    /// <param name="id">The number.</param>
    /// <returns>The drop; <c>null</c> if there is none.</returns>
    public MapDrop? GetDrop(ushort id) => this.GetObject(id) as MapDrop;

    /// <summary>Adds an object at its position. It gets a number if it takes one.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The task. It fails if a plug-in failed, but the object is on the map then.</returns>
    /// <exception cref="InvalidOperationException">The object is already on a map, a drop was there before, or there is no free number.</exception>
    public async ValueTask AddAsync(ILocateable obj) => await this.Add(obj)().ConfigureAwait(false);

    /// <summary>Removes an object. Its number is free again at once.</summary>
    /// <param name="obj">The object.</param>
    /// <returns><c>false</c> if it isn't on the map.</returns>
    public async ValueTask<bool> RemoveAsync(ILocateable obj)
    {
        if (this.Remove(obj) is not { } show)
        {
            return false;
        }

        await show().ConfigureAwait(false);
        return true;
    }

    /// <summary>Moves an object and shows it.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="target">The new position.</param>
    /// <param name="moveType">How it moves.</param>
    /// <param name="notice">Who is told about the move.</param>
    /// <returns><c>false</c> if the object isn't on the map. Its position stays then.</returns>
    public ValueTask<bool> MoveAsync(ILocateable obj, Point target, MoveType moveType, MoveNotice notice = MoveNotice.Everybody)
        => ShowAsync(this.QueueMove(obj, target, moveType, notice));

    /// <summary>Looks who sees an object after a step of its walk has already changed the position.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="notice">Who is told that it walks. Not every step is told, so by default nobody.</param>
    /// <returns><c>false</c> if the object isn't on the map.</returns>
    public ValueTask<bool> UpdatePositionAsync(ILocateable obj, MoveNotice notice = MoveNotice.Nobody)
        => ShowAsync(this.QueueMove(obj, null, MoveType.Walk, notice));

    /// <summary>Gets everybody around a tile who can be attacked, sector by sector.</summary>
    /// <remarks>Unconfirmed: the distance is rounded down, and the dead aren't left out.</remarks>
    /// <param name="center">The tile.</param>
    /// <param name="range">The largest distance.</param>
    /// <returns>Those who are there at the moment.</returns>
    public IReadOnlyList<IAttackable> GetAttackablesInRange(Point center, int range)
    {
        var around = this._areaOfInterest.GetObjectsAround(center, range);
        if (around.Count == 0)
        {
            return [];
        }

        List<IAttackable> result = [];
        for (var i = 0; i < around.Count; i++)
        {
            if (around[i] is IAttackable attackable && (int)center.EuclideanDistanceTo(attackable.Position) <= range)
            {
                result.Add(attackable);
            }
        }

        return result;
    }

    /// <summary>Shows a change. Call it without holding a lock.</summary>
    /// <param name="change">The change, if there is one.</param>
    /// <returns><c>false</c> without a change.</returns>
    internal static ValueTask<bool> ShowAsync(AreaChange? change)
    {
        if (change is null)
        {
            return ValueTask.FromResult(false);
        }

        var show = change.ShowAsync();
        return show.IsCompletedSuccessfully ? ValueTask.FromResult(true) : AwaitShowAsync(show);
    }

    /// <summary>Gets what lies around a tile.</summary>
    /// <param name="center">The tile.</param>
    /// <param name="range">The largest distance, rounded down.</param>
    /// <returns>What is there at the moment.</returns>
    internal IReadOnlyList<MapDrop> GetDropsInRange(Point center, int range)
    {
        var around = this._areaOfInterest.GetObjectsAround(center, range);
        if (around.Count == 0)
        {
            return [];
        }

        List<MapDrop> result = [];
        for (var i = 0; i < around.Count; i++)
        {
            if (around[i] is MapDrop drop && (int)center.EuclideanDistanceTo(drop.Position) <= range)
            {
                result.Add(drop);
            }
        }

        return result;
    }

    /// <summary>Ends everything on the map. One which can't end doesn't keep the others.</summary>
    internal void Clear()
    {
        this.Population?.Dispose();
        foreach (var item in this.GetObjects())
        {
            try
            {
                (item as MapDrop)?.OnRemoved();
                if (item is NonPlayerCharacter and IDisposable npc)
                {
                    npc.Dispose();
                }
            }
            catch (Exception exception)
            {
                this.Logger.LogError(exception, "Something on map {Number} can't end.", this.Definition.Number);
            }
        }
    }

    /// <summary>Puts something on the ground.</summary>
    /// <param name="drop">What it is.</param>
    /// <returns><c>false</c> if there are too many drops already. Then it doesn't lie there.</returns>
    internal async ValueTask<bool> TryAddDropAsync(MapDrop drop)
    {
        Func<ValueTask> show;
        try
        {
#pragma warning disable VSTHRD103 // The other method would also show it within this block.
            show = this.Add(drop);
#pragma warning restore VSTHRD103
        }
        catch (InvalidOperationException ex)
        {
            this.Logger.LogWarning(ex, "Nothing more can be dropped on the map {Map}.", this.Definition.Number);
            return false;
        }

        try
        {
            await show().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // It lies there nevertheless.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this.Logger.LogError(ex, "A drop on the map {Map} wasn't told to everybody.", this.Definition.Number);
        }

        return true;
    }

    /// <summary>Adds an object at its position, but doesn't show it yet.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>Shows it and tells the plug-ins. Call it once, and without holding a lock.</returns>
    /// <exception cref="InvalidOperationException">The object is already on a map, a drop was there before, or there is no free number.</exception>
    internal Func<ValueTask> Add(ILocateable obj)
    {
        var presence = MapPresence.Of(obj);
        AreaChange change;
        TaskCompletionSource told;
        lock (presence.Gate)
        {
            if (presence.Map is not null)
            {
                throw new InvalidOperationException("The object is already on a map.");
            }

            if (obj is MapDrop drop && (!drop.IsNew || drop.CurrentMap != this))
            {
                throw new InvalidOperationException("The drop was made for another map, or it was already on the ground.");
            }

            presence.Map = this;
            try
            {
                // Whoever finds the drop can also take it.
                (obj as MapDrop)?.OnAdded();
                change = this.Place(obj);
            }
            catch
            {
                (obj as MapDrop)?.OnNotAdded();
                presence.Map = null;
                throw;
            }

            told = this.TellPlugIns(() => this.ObjectAdded, obj, change);
        }

        (obj as MapDrop)?.StartTime();
        return () => ShowAsync(change, presence.Events, told);
    }

    /// <summary>Removes an object, but doesn't show it yet.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>Shows it and tells the plug-ins. Call it once, and without holding a lock; <c>null</c> if the object isn't on the map.</returns>
    internal Func<ValueTask>? Remove(ILocateable obj)
    {
        var presence = MapPresence.Of(obj);
        AreaChange change;
        TaskCompletionSource told;
        lock (presence.Gate)
        {
            if (presence.Map != this || this._areaOfInterest.Remove(obj) is not { } removal)
            {
                return null;
            }

            change = removal;
            told = this.TellPlugIns(() => this.ObjectRemoved, obj, change);
            this._objects.TryRemove(new(obj.Id, obj));
            this._numbers.Release(obj.Id);
            (obj as MapDrop)?.OnRemoved();
            if (obj is IWorldObserver and ISupportIdUpdate observer)
            {
                observer.Id = 0;
            }

            presence.Map = null;
        }

        return () => ShowAsync(change, presence.Events, told);
    }

    /// <summary>Moves an object, but doesn't show it yet.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="target">The new position; <c>null</c> if a walk has already changed it.</param>
    /// <param name="moveType">How it moves.</param>
    /// <param name="notice">Who is told about the move.</param>
    /// <returns>The change to show; <c>null</c> if the object isn't on the map.</returns>
    internal AreaChange? QueueMove(ILocateable obj, Point? target, MoveType moveType, MoveNotice notice) => this._areaOfInterest.Move(obj, target, moveType, notice);

    /// <summary>Shows something about an object to all others who see it. It doesn't wait for clients.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="show">Shows it to one of them.</param>
    /// <returns><c>false</c> if the object isn't on the map.</returns>
    internal ValueTask<bool> NotifyAsync(ILocateable obj, Func<IWorldObserver, ValueTask> show)
    {
        AreaChange? change;
        lock (MapPresence.Of(obj).Gate)
        {
            change = this.QueueNotice(obj, show);
        }

        return ShowAsync(change);
    }

    /// <summary>Lets an object appear or disappear for all others, if it has become visible or invisible. It doesn't wait for clients.</summary>
    /// <param name="obj">The object.</param>
    /// <returns><c>false</c> if nothing changes, or if the object isn't on the map.</returns>
    internal ValueTask<bool> UpdateVisibilityAsync(ILocateable obj)
    {
        AreaChange? change;
        lock (MapPresence.Of(obj).Gate)
        {
            change = this._areaOfInterest.UpdateVisibility(obj);
        }

        return ShowAsync(change);
    }

    /// <summary>Takes an object out of everybody's view and puts it back as new, with the same number. Plug-ins aren't told.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="change">Changes the object, also its position, while nobody sees it. It must not use the map.</param>
    /// <returns><c>false</c> if the object isn't on the map. It isn't changed then.</returns>
    internal async ValueTask<bool> ReturnAsync(ILocateable obj, Action change)
    {
        var presence = MapPresence.Of(obj);
        AreaChange leaving;
        AreaChange coming;
        lock (presence.Gate)
        {
            if (presence.Map != this || this._areaOfInterest.Remove(obj) is not { } removal)
            {
                return false;
            }

            leaving = removal;
            change();
            coming = this._areaOfInterest.Add(obj);
        }

        await leaving.ShowAsync().ConfigureAwait(false);
        await coming.ShowAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Shows something about an object to all others who see it. Call it under the gate of the object, so that the order is right,
    /// and show the result without the gate.
    /// </summary>
    /// <param name="obj">The object.</param>
    /// <param name="show">Shows it to one of them.</param>
    /// <returns>The change to show; <c>null</c> if the object isn't on the map.</returns>
    internal AreaChange? QueueNotice(ILocateable obj, Func<IWorldObserver, ValueTask> show) => this._areaOfInterest.Notify(obj, show);

    /// <summary>Lets an object take a step of its walk. It's shown with the result.</summary>
    /// <param name="obj">The object.</param>
    /// <param name="notice">Who is told about the walk.</param>
    /// <param name="step">Changes the position of the object. It returns <c>false</c> if the object can't take the step anymore. It must
    /// not use the map or a walker.</param>
    /// <returns>The change to show; <c>null</c> without a step.</returns>
    internal AreaChange? QueueStep(ILocateable obj, MoveNotice notice, Func<bool> step) => this._areaOfInterest.Step(obj, notice, step);

    private static async ValueTask<bool> AwaitShowAsync(ValueTask show)
    {
        await show.ConfigureAwait(false);
        return true;
    }

    private static async ValueTask ShowAsync(AreaChange change, WorkQueue events, TaskCompletionSource told)
    {
        try
        {
            await change.ShowAsync().ConfigureAwait(false);
        }
        finally
        {
            events.Start();
            await WorkQueue.WaitAsync(told).ConfigureAwait(false);
        }
    }

    private AreaChange Place(ILocateable obj)
    {
        if (obj is not ISupportIdUpdate numbered)
        {
            return this._areaOfInterest.Add(obj);
        }

        var oldNumber = obj.Id;
        var number = obj is MapDrop ? this._numbers.TakeForDrop() : this._numbers.TakeForObject();
        numbered.Id = number;
        this._objects[number] = obj;
        try
        {
            return this._areaOfInterest.Add(obj);
        }
        catch
        {
            this._objects.TryRemove(new(number, obj));
            this._numbers.Release(number);
            numbered.Id = oldNumber;
            throw;
        }
    }

    private TaskCompletionSource TellPlugIns(Func<AsyncEventHandler<BucketItemEventArgs<ILocateable>>?> getEvent, ILocateable obj, AreaChange change)
    {
        var args = new BucketItemEventArgs<ILocateable>(obj, change.Bucket, obj.Id);
        return MapPresence.Of(obj).Events.Add(async () =>
        {
            try
            {
                await getEvent().SafeInvokeAsync(args).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                // The caller gets it too, but not everybody can wait for it.
                this.Logger.LogError(exception, "A plug-in failed when object {Number} came to the map or left it.", args.Number);
                throw;
            }
        });
    }
}
