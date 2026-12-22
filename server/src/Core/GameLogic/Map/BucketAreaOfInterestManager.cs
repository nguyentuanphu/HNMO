// <copyright file="BucketAreaOfInterestManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>
/// Shows each observer the objects in the buckets around them.
/// </summary>
/// <remarks>
/// One lock covers everything which changes. The messages for the observers are made under it, so each observer gets
/// them in the order in which things happened, but they are sent without it.
/// Unconfirmed: that an observer always sees itself, and that whoever leaves the map isn't told what they don't see anymore.
/// </remarks>
public sealed class BucketAreaOfInterestManager : IAreaOfInterestManager
{
    private readonly Lock _lock = new();
    private readonly BucketMap<ILocateable> _map = new();
    private readonly Dictionary<ILocateable, Entry> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Bucket<ILocateable>, List<Entry>> _watchers = [];

    /// <inheritdoc />
    public AreaChange Add(ILocateable obj)
    {
        var messages = new Messages();
        lock (this._lock)
        {
            var bucket = this._map[obj.Position];
            var entry = new Entry(obj, bucket);
            if (!this._entries.TryAdd(obj, entry))
            {
                throw new InvalidOperationException("The object is already on the map.");
            }

            bucket.Add(obj);
            foreach (var watcher in this.GetWatchers(bucket))
            {
                messages.Add(watcher, x => ScopeViews.AppearAsync(x, [obj], true));
            }

            if (entry.Observer is { } observer)
            {
                var seen = this.Watch(entry, observer, this.GetBucketsAround(obj.Position, observer)).Entering;
                messages.Add(entry, x => ScopeViews.AppearAsync(x, seen, false));
            }

            return new(bucket, messages.SendAsync);
        }
    }

    /// <inheritdoc />
    public AreaChange? Remove(ILocateable obj)
    {
        var messages = new Messages();
        lock (this._lock)
        {
            if (!this._entries.Remove(obj, out var entry))
            {
                return null;
            }

            if (entry.Observer is { } observer)
            {
                var seen = this.Watch(entry, observer, []).Leaving;
                messages.Add(entry, x => ScopeViews.DetachAsync(x, seen));
            }

            var leavingObject = new LeavingObject(obj);
            entry.Bucket.Remove(obj);
            foreach (var watcher in this.GetWatchers(entry.Bucket))
            {
                messages.Add(watcher, x => ScopeViews.DisappearAsync(x, [leavingObject]));
            }

            return new(entry.Bucket, messages.SendAsync);
        }
    }

    /// <inheritdoc />
    public AreaChange? Move(ILocateable obj, Point? target, MoveType moveType, MoveNotice notice)
    {
        var messages = new Messages();
        lock (this._lock)
        {
            if (!this._entries.TryGetValue(obj, out var entry))
            {
                return null;
            }

            obj.Position = target ?? obj.Position;
            var staying = this.ChangeBucket(entry, messages);
            if (entry.Observer is { } observer)
            {
                var (leaving, entering) = this.Watch(entry, observer, this.GetBucketsAround(obj.Position, observer));
                if (leaving.Count > 0)
                {
                    LeavingObject[] leavingObjects = [.. leaving.Select(x => new LeavingObject(x))];
                    messages.Add(entry, x => ScopeViews.DisappearAsync(x, leavingObjects));
                }

                if (entering.Count > 0)
                {
                    messages.Add(entry, x => ScopeViews.AppearAsync(x, entering, false));
                }

                if (notice == MoveNotice.Everybody)
                {
                    staying.Add(entry);
                }
            }

            if (notice != MoveNotice.Nobody)
            {
                staying.ForEach(watcher => messages.Add(watcher, x => x.InvokeViewPlugInAsync<IObjectMovedPlugIn>(view => view.ObjectMovedAsync(obj, moveType))));
            }

            return new(entry.Bucket, messages.SendAsync);
        }
    }

    /// <summary>Puts an object into the bucket of its position.</summary>
    /// <returns>The other observers who see the object before and after.</returns>
    private List<Entry> ChangeBucket(Entry entry, Messages messages)
    {
        var obj = entry.Object;
        var (old, current) = (entry.Bucket, this._map[obj.Position]);
        var before = this.GetWatchers(old).Where(x => x != entry).ToList();
        if (old == current)
        {
            return before;
        }

        old.Remove(obj);
        current.Add(obj);
        entry.Bucket = current;
        var after = this.GetWatchers(current).Where(x => x != entry).ToList();
        var leavingObject = new LeavingObject(obj);
        foreach (var watcher in before.Except(after))
        {
            messages.Add(watcher, x => ScopeViews.DisappearAsync(x, [leavingObject]));
        }

        foreach (var watcher in after.Except(before))
        {
            messages.Add(watcher, x => ScopeViews.AppearAsync(x, [obj], false));
        }

        return [.. before.Intersect(after)];
    }

    /// <summary>Changes the buckets which somebody observes.</summary>
    /// <returns>The objects which they don't see anymore and the ones which they see now, without themselves unless they come or go.</returns>
    private (List<ILocateable> Leaving, List<ILocateable> Entering) Watch(Entry entry, IBucketMapObserver observer, List<Bucket<ILocateable>> buckets)
    {
        var old = observer.ObservingBuckets.ToList();
        if (old.SequenceEqual(buckets))
        {
            return ([], []);
        }

        var (leaving, entering) = (old.Except(buckets).ToList(), buckets.Except(old).ToList());
        leaving.ForEach(x => this._watchers[x].Remove(entry));
        entering.ForEach(x => this.GetWatchers(x).Add(entry));
        observer.ObservingBuckets.Clear();
        buckets.ForEach(observer.ObservingBuckets.Add);

        var staysOnMap = old.Count > 0 && buckets.Count > 0;
        return (GetObjects(leaving), GetObjects(entering));

        List<ILocateable> GetObjects(List<Bucket<ILocateable>> from) => [.. from.SelectMany(x => x).Where(x => !staysOnMap || x != entry.Object)];
    }

    private List<Bucket<ILocateable>> GetBucketsAround(Point position, IBucketMapObserver observer)
        => [.. this._map.GetBucketsInRange(position, observer.InfoRange + MapSectors.RangeMargin)];

    private List<Entry> GetWatchers(Bucket<ILocateable> bucket)
    {
        if (!this._watchers.TryGetValue(bucket, out var result))
        {
            result = [];
            this._watchers.Add(bucket, result);
        }

        return result;
    }

    /// <summary>An object on the map.</summary>
    private sealed class Entry(ILocateable obj, Bucket<ILocateable> bucket)
    {
        public ILocateable Object { get; } = obj;

        public IBucketMapObserver? Observer { get; } = obj as IBucketMapObserver;

        public ViewQueue Queue { get; } = new();

        public Bucket<ILocateable> Bucket { get; set; } = bucket;
    }

    /// <summary>What one change shows to the observers.</summary>
    private sealed class Messages
    {
        private readonly List<(ViewQueue Queue, TaskCompletionSource Done)> _entries = [];

        public void Add(Entry receiver, Func<IWorldObserver, ValueTask> show)
            => this._entries.Add((receiver.Queue, receiver.Queue.Add(() => show(receiver.Observer!))));

        public ValueTask SendAsync() => this._entries.Count == 0 ? default : ViewQueue.ShowAllAsync(this._entries);
    }
}
