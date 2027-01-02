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
/// One lock covers everything which changes. Under it, the messages are put into the queues of the observers, so that
/// each of them is told in the order in which things happened. The lists of observers of the objects have queues of
/// their own, because they must not depend on clients.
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
        var change = new Change();
        lock (this._lock)
        {
            var bucket = this._map[obj.Position];
            var entry = new Entry(obj, bucket);
            if (!this._entries.TryAdd(obj, entry))
            {
                throw new InvalidOperationException("The object is already on the map.");
            }

            bucket.Add(obj);
            foreach (var watcher in this.GetViewers(entry, bucket))
            {
                change.Appear(watcher, [obj], true);
            }

            if (entry.Observer is { } observer)
            {
                var seen = this.Watch(entry, observer, this.GetBucketsAround(obj.Position, observer)).Entering;
                change.Appear(entry, seen, false);
            }

            return change.Finish(bucket);
        }
    }

    /// <inheritdoc />
    public AreaChange? Remove(ILocateable obj)
    {
        var change = new Change();
        lock (this._lock)
        {
            if (!this._entries.Remove(obj, out var entry))
            {
                return null;
            }

            if (entry.Observer is { } observer)
            {
                change.Detach(observer, this.Watch(entry, observer, []).Leaving);
            }

            entry.Bucket.Remove(obj);
            foreach (var watcher in this.GetViewers(entry, entry.Bucket))
            {
                change.Disappear(watcher, [obj]);
            }

            return change.Finish(entry.Bucket);
        }
    }

    /// <inheritdoc />
    public AreaChange? Move(ILocateable obj, Point? target, MoveType moveType, MoveNotice notice)
        => this.Step(obj, moveType, notice, () =>
        {
            // Without a target nothing is written, because a walk changes the position without this lock.
            if (target is { } position)
            {
                obj.Position = position;
            }

            return true;
        });

    /// <inheritdoc />
    public AreaChange? Step(ILocateable obj, MoveNotice notice, Func<bool> step) => this.Step(obj, MoveType.Walk, notice, step);

    /// <inheritdoc />
    public IReadOnlyList<ILocateable> GetObjectsAround(Point center, int range)
    {
        lock (this._lock)
        {
            var result = new List<ILocateable>();
            foreach (var bucket in this._map.GetBucketsInRange(center, range))
            {
                foreach (var item in bucket)
                {
                    result.Add(item);
                }
            }

            return result;
        }
    }

    /// <inheritdoc />
    public AreaChange? Notify(ILocateable obj, Func<IWorldObserver, ValueTask> show)
    {
        var change = new Change();
        lock (this._lock)
        {
            if (!this._entries.TryGetValue(obj, out var entry) || entry.IsHidden)
            {
                return null;
            }

            var watchers = this.GetWatchers(entry.Bucket);
            if (watchers.Count == 0)
            {
                return null;
            }

            var numbered = new NumberedObject(obj);
            for (var i = 0; i < watchers.Count; i++)
            {
                var watcher = watchers[i];
                if (watcher != entry)
                {
                    change.Show(watcher, x => numbered.IsCurrent && !watcher.NotShown.Contains(numbered.Id) ? show(x) : default);
                }
            }

            return change.Finish(entry.Bucket);
        }
    }

    /// <inheritdoc />
    public AreaChange? UpdateVisibility(ILocateable obj)
    {
        var change = new Change();
        lock (this._lock)
        {
            if (!this._entries.TryGetValue(obj, out var entry) || entry.IsHidden == Entry.IsInvisible(obj))
            {
                return null;
            }

            if (entry.IsHidden)
            {
                entry.IsHidden = false;
                this.GetViewers(entry, entry.Bucket).ForEach(watcher => change.Appear(watcher, [obj], false));
            }
            else
            {
                this.GetViewers(entry, entry.Bucket).ForEach(watcher => change.Disappear(watcher, [obj]));
                entry.IsHidden = true;
            }

            return change.Finish(entry.Bucket);
        }
    }

    private AreaChange? Step(ILocateable obj, MoveType moveType, MoveNotice notice, Func<bool> step)
    {
        var change = new Change();
        lock (this._lock)
        {
            if (!this._entries.TryGetValue(obj, out var entry) || !step())
            {
                return null;
            }

            var staying = this.ChangeBucket(entry, change);
            if (entry.Observer is { } observer)
            {
                var (leaving, entering) = this.Watch(entry, observer, this.GetBucketsAround(obj.Position, observer));
                if (leaving.Count > 0)
                {
                    change.Disappear(entry, leaving);
                }

                if (entering.Count > 0)
                {
                    change.Appear(entry, entering, false);
                }

                if (notice == MoveNotice.Everybody)
                {
                    staying.Add(entry);
                }
            }

            if (notice != MoveNotice.Nobody)
            {
                var moved = new NumberedObject(obj);
                for (var i = 0; i < staying.Count; i++)
                {
                    var watcher = staying[i];
                    change.Show(watcher, x => watcher == entry || (moved.IsCurrent && !watcher.NotShown.Contains(moved.Id)) ? x.ShowAsync<IObjectMovedPlugIn>(view => view.ObjectMovedAsync(obj, moveType)) : default);
                }
            }

            return change.Finish(entry.Bucket);
        }
    }

    /// <summary>Puts an object into the bucket of its position.</summary>
    /// <returns>The other observers who see the object before and after.</returns>
    private List<Entry> ChangeBucket(Entry entry, Change change)
    {
        var obj = entry.Object;
        var (old, current) = (entry.Bucket, this._map[obj.Position]);
        var before = this.GetViewers(entry, old);
        if (old == current)
        {
            return before;
        }

        old.Remove(obj);
        current.Add(obj);
        entry.Bucket = current;
        var after = this.GetViewers(entry, current);
        foreach (var watcher in before)
        {
            if (!after.Contains(watcher))
            {
                change.Disappear(watcher, [obj]);
            }
        }

        foreach (var watcher in after)
        {
            if (!before.Contains(watcher))
            {
                change.Appear(watcher, [obj], false);
            }
        }

        var staying = new List<Entry>(Math.Min(before.Count, after.Count));
        foreach (var watcher in before)
        {
            if (after.Contains(watcher))
            {
                staying.Add(watcher);
            }
        }

        return staying;
    }

    /// <summary>Changes the buckets which somebody observes.</summary>
    /// <returns>The objects which they don't see anymore and the ones which they see now, without themselves unless they come or go.</returns>
    private (List<ILocateable> Leaving, List<ILocateable> Entering) Watch(Entry entry, IBucketMapObserver observer, List<Bucket<ILocateable>> buckets)
    {
        var old = observer.ObservingBuckets;
        if (old.Count == buckets.Count)
        {
            var same = true;
            for (var i = 0; i < buckets.Count; i++)
            {
                if (!ReferenceEquals(old[i], buckets[i]))
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return ([], []);
            }
        }

        List<Bucket<ILocateable>> leaving = [];
        for (var i = 0; i < old.Count; i++)
        {
            var b = old[i];
            if (!buckets.Contains(b))
            {
                leaving.Add(b);
                this._watchers[b].Remove(entry);
            }
        }

        List<Bucket<ILocateable>> entering = [];
        for (var i = 0; i < buckets.Count; i++)
        {
            var b = buckets[i];
            if (!old.Contains(b))
            {
                entering.Add(b);
                this.GetWatchers(b).Add(entry);
            }
        }

        var staysOnMap = old.Count > 0 && buckets.Count > 0;
        observer.ObservingBuckets.Clear();
        for (var i = 0; i < buckets.Count; i++)
        {
            observer.ObservingBuckets.Add(buckets[i]);
        }

        return (GetObjects(leaving), GetObjects(entering));

        List<ILocateable> GetObjects(List<Bucket<ILocateable>> from)
        {
            if (from.Count == 0)
            {
                return [];
            }

            List<ILocateable> objects = [];
            for (var i = 0; i < from.Count; i++)
            {
                foreach (var x in from[i])
                {
                    if (x == entry.Object ? !staysOnMap : !this._entries[x].IsHidden)
                    {
                        objects.Add(x);
                    }
                }
            }

            return objects;
        }
    }

    private List<Bucket<ILocateable>> GetBucketsAround(Point position, IBucketMapObserver observer)
        => [.. this._map.GetBucketsInRange(position, observer.InfoRange + MapSectors.RangeMargin)];

    /// <summary>Gets the others who see an object if it's in a bucket. Nobody sees a hidden one.</summary>
    private List<Entry> GetViewers(Entry entry, Bucket<ILocateable> bucket)
    {
        if (entry.IsHidden)
        {
            return [];
        }

        var watchers = this.GetWatchers(bucket);
        var result = new List<Entry>(watchers.Count);
        foreach (var watcher in watchers)
        {
            if (watcher != entry)
            {
                result.Add(watcher);
            }
        }

        return result;
    }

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

        public Bucket<ILocateable> Bucket { get; set; } = bucket;

        /// <summary>Gets or sets a value indicating whether the others don't see it.</summary>
        public bool IsHidden { get; set; } = IsInvisible(obj);

        /// <summary>Gets the numbers of near objects which the observer never saw. Only their queue uses it.</summary>
        public HashSet<ushort> NotShown { get; } = [];

        public static bool IsInvisible(ILocateable obj) => obj is IAttackable { IsInvisible: true };
    }

    /// <summary>Collects what one change means for the observers.</summary>
    private sealed class Change
    {
        private readonly List<WorkQueue> _queues = [];
        private readonly List<(WorkQueue Queue, TaskCompletionSource Done)> _links = [];

        public void Appear(Entry watcher, List<ILocateable> objects, bool isNew)
        {
            NumberedObject[] numbered = [.. objects.Select(x => new NumberedObject(x))];
            this.Link(objects, x => x.AddObserverAsync(watcher.Observer!));
            this.Show(watcher, x => ScopeViews.AppearAsync(x, numbered, watcher.NotShown, isNew));
        }

        public void Disappear(Entry watcher, List<ILocateable> objects)
        {
            NumberedObject[] numbered = [.. objects.Select(x => new NumberedObject(x))];
            this.Detach(watcher.Observer!, objects);
            this.Show(watcher, x => ScopeViews.DisappearAsync(x, numbered, watcher.NotShown));
        }

        public void Detach(IWorldObserver observer, List<ILocateable> objects) => this.Link(objects, x => x.RemoveObserverAsync(observer));

        public void Show(Entry watcher, Func<IWorldObserver, ValueTask> show)
        {
            var queue = MapPresence.Of(watcher.Observer!).Views;
            queue.Add(() => show(watcher.Observer!));
            this._queues.Add(queue);
        }

        public AreaChange Finish(Bucket<ILocateable> bucket) => new(bucket, this.ShowAsync);

        private void Link(List<ILocateable> objects, Func<IObservable, ValueTask> change)
        {
            foreach (var observable in objects.OfType<IObservable>())
            {
                var queue = MapPresence.Of(observable).Links;
                this._links.Add((queue, queue.Add(() => change(observable))));
            }
        }

        private ValueTask ShowAsync()
        {
            if (this._links.Count == 0)
            {
                for (var i = 0; i < this._queues.Count; i++)
                {
                    this._queues[i].Start();
                }

                return ValueTask.CompletedTask;
            }

            return this.ShowWithLinksAsync();
        }

        private async ValueTask ShowWithLinksAsync()
        {
            for (var i = 0; i < this._links.Count; i++)
            {
                this._links[i].Queue.Start();
            }

            try
            {
                // This also has to be waited for inside of a view. It's no problem as long as nobody keeps the observer
                // lock of an object while showing something.
#pragma warning disable VSTHRD003
                var tasks = new Task[this._links.Count];
                for (var i = 0; i < this._links.Count; i++)
                {
                    tasks[i] = this._links[i].Done.Task;
                }

                await Task.WhenAll(tasks).ConfigureAwait(false);
#pragma warning restore VSTHRD003
            }
            finally
            {
                for (var i = 0; i < this._queues.Count; i++)
                {
                    this._queues[i].Start();
                }
            }
        }
    }
}
