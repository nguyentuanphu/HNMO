// <copyright file="BucketAreaOfInterestManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Nito.AsyncEx;

/// <summary>
/// A area of interest manager which works with a bucket map.
/// </summary>
internal class BucketAreaOfInterestManager : IAreaOfInterestManager
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BucketAreaOfInterestManager" /> class.
    /// </summary>
    /// <param name="chunkSize">Size of the chunk.</param>
    public BucketAreaOfInterestManager(int chunkSize)
    {
        this.Map = new BucketMap<ILocateable>(0x100, true, chunkSize / 2, chunkSize);
    }

    /// <summary>
    /// Gets the underlying bucket map.
    /// </summary>
    protected BucketMap<ILocateable> Map { get; }

    /// <inheritdoc/>
    public async ValueTask AddObjectAsync(ILocateable obj)
    {
        var newBucket = this.Map[obj.Position];
        if (obj is IHasBucketInformation bucketInfo)
        {
            var entry = new MapEntry(this);
            lock (bucketInfo)
            {
                // All at once: a removal at the same moment (a player leaves the game while it respawns) ends either the
                // previous stay or this one. In between it would forget the bucket, but the object would still get into it.
                bucketInfo.MapEntry?.End();
                bucketInfo.OldBucket = null;
                bucketInfo.NewBucket = newBucket;
                bucketInfo.MapEntry = entry;
            }

            await newBucket.AddAsync(obj, () => entry.IsActive).ConfigureAwait(false);
        }
        else
        {
            await newBucket.AddAsync(obj).ConfigureAwait(false);
        }

        if (obj is IBucketMapObserver observingPlayer)
        {
            await this.UpdateObservingBucketsAsync(obj.Position, observingPlayer).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// This needs to take into account, that the <see cref="Walker"/> might change the <see cref="ILocateable.Position"/>,
    /// but not updating the buckets. So accessing the bucket of the current coordinates might not be the current bucket!.
    /// </remarks>
    public async ValueTask RemoveObjectAsync(ILocateable obj)
    {
        if (obj is IHasBucketInformation bucketInfo)
        {
            // we remove the object from all known buckets and set old/new bucket to null
            Bucket<ILocateable>? oldBucket;
            Bucket<ILocateable>? newBucket;
            lock (bucketInfo)
            {
                // From here on, a move which is under way doesn't add the object to its new bucket anymore.
                bucketInfo.MapEntry?.End();
                oldBucket = bucketInfo.OldBucket;
                newBucket = bucketInfo.NewBucket;

                bucketInfo.OldBucket = newBucket;
                bucketInfo.NewBucket = null;
            }

            var wasInNewBucket = newBucket is not null && await newBucket.RemoveAsync(obj).ConfigureAwait(false);
            var wasInOldBucket = oldBucket is not null && await oldBucket.RemoveAsync(obj).ConfigureAwait(false);
            if (newBucket is not null && oldBucket is not null && !wasInNewBucket)
            {
                // The object left while it was moving between two buckets. Who observes both took the removal from the
                // old one for a move, so we have to tell that the object is really gone.
                await newBucket.NotifyRemovedAsync(obj).ConfigureAwait(false);
                if (!wasInOldBucket)
                {
                    await oldBucket.NotifyRemovedAsync(obj).ConfigureAwait(false);
                }
            }

            bucketInfo.OldBucket = null;
        }
        else
        {
            await this.Map[obj.Position].RemoveAsync(obj).ConfigureAwait(false);
        }

        if (obj is IBucketMapObserver observingPlayer)
        {
            // A last step of a walk may still change the observed buckets meanwhile, so we go on with a copy.
            Bucket<ILocateable>[] buckets;
            lock (observingPlayer.ObservingBuckets)
            {
                buckets = observingPlayer.ObservingBuckets.ToArray();
                observingPlayer.ObservingBuckets.Clear();
                foreach (var bucket in buckets)
                {
                    bucket.ItemAdded -= observingPlayer.LocateableAddedAsync;
                    bucket.ItemRemoved -= observingPlayer.LocateableRemovedAsync;
                }
            }

            if (buckets.Any(b => b.Count > 0))
            {
                await observingPlayer.LocateablesOutOfScopeAsync(buckets.SelectMany(o => o)).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask MoveObjectAsync(ILocateable obj, Point target, AsyncLock moveLock, MoveType moveType, bool notifyMovedObject = true, bool notifyObservers = true)
    {
        var entry = (obj as IHasBucketInformation)?.MapEntry;
        if (!this.IsOnThisMap(obj, entry))
        {
            // The object left this map just before, e.g. a player went through a gate while a walk request was under way.
            return;
        }

        var differentBucket = await this.MoveObjectOnMapAsync(obj, entry, target, moveLock, moveType).ConfigureAwait(false);
        if (!this.IsOnThisMap(obj, entry))
        {
            return;
        }

        if (notifyObservers && obj is IObservable observable)
        {
            await observable.ForEachWorldObserverAsync<IObjectMovedPlugIn>(p => p.ObjectMovedAsync(obj, moveType), notifyMovedObject).ConfigureAwait(false);
        }

        var observingPlayer = obj as IBucketMapObserver;
        if (differentBucket && observingPlayer != null)
        {
            await this.UpdateObservingBucketsAsync(target, observingPlayer).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<ILocateable> GetInRange(Point point, int range)
    {
        return this.Map.GetInRange(point, range);
    }

    /// <summary>
    /// Updates the observing buckets, and notifies the <paramref name="player"/> about new objects which are in scope, and old objects which are out of scope.
    /// </summary>
    /// <param name="newPoint">The new coordinates on the map.</param>
    /// <param name="player">The player.</param>
    protected async ValueTask UpdateObservingBucketsAsync(Point newPoint, IBucketMapObserver player)
    {
        var curbuckets = this.Map.GetBucketsInRange(newPoint, player.InfoRange).ToList(); // All buckets in range
        List<Bucket<ILocateable>> oldbuckets; // Buckets which are not meant to be observed anymore
        List<Bucket<ILocateable>> newbuckets; // New buckets for observation
        lock (player.ObservingBuckets)
        {
            if (!this.IsOnThisMap(player, (player as IHasBucketInformation)?.MapEntry))
            {
                return;
            }

            oldbuckets = player.ObservingBuckets.Where(i => !curbuckets.Contains(i)).ToList();
            newbuckets = curbuckets.Where(i => !player.ObservingBuckets.Contains(i)).ToList();

            oldbuckets.ForEach(i =>
            {
                i.ItemAdded -= player.LocateableAddedAsync;
                i.ItemRemoved -= player.LocateableRemovedAsync;
            });
            newbuckets.ForEach(i =>
            {
                i.ItemAdded += player.LocateableAddedAsync;
                i.ItemRemoved += player.LocateableRemovedAsync;
            });

            oldbuckets.ForEach(b => player.ObservingBuckets.Remove(b));
            newbuckets.ForEach(player.ObservingBuckets.Add);
        }

        if (oldbuckets.Any(b => b.Count > 0))
        {
            await player.LocateablesOutOfScopeAsync(oldbuckets.SelectMany(o => o)).ConfigureAwait(false);
        }

        if (newbuckets.Any(b => b.Count > 0))
        {
            await player.NewLocateablesInScopeAsync(newbuckets.SelectMany(o => o)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determines whether the object is on this map. Objects without bucket information are always assumed to be.
    /// </summary>
    /// <param name="obj">The object.</param>
    /// <param name="entry">The stay on the map, to which the check applies.</param>
    /// <returns><c>true</c>, if it's on this map.</returns>
    private bool IsOnThisMap(object obj, MapEntry? entry) => obj is not IHasBucketInformation || (entry is { IsActive: true } && ReferenceEquals(entry.Owner, this));

    private async ValueTask<bool> MoveObjectOnMapAsync(ILocateable obj, MapEntry? entry, Point target, AsyncLock moveLock, MoveType moveType)
    {
        if (moveType == MoveType.Walk)
        {
            if (obj is ISupportWalk supportWalk)
            {
                target = supportWalk.WalkTarget;
            }
        }

        var differentBucket = obj.Position.X / this.Map.BucketSideLength != target.X / this.Map.BucketSideLength
                              || obj.Position.Y / this.Map.BucketSideLength != target.Y / this.Map.BucketSideLength;

        if (!differentBucket)
        {
            if (moveType != MoveType.Walk)
            {
                obj.Position = target;
            }

            return false;
        }

        using (await moveLock.LockAsync().ConfigureAwait(false))
        {
            var oldPosition = obj.Position;
            Bucket<ILocateable>? oldBucket;
            Bucket<ILocateable> newBucket = this.Map[target];
            Func<bool>? isStillOnMap = null;
            if (obj is IHasBucketInformation bucketInfo && entry is not null)
            {
                isStillOnMap = () => entry.IsActive;
                lock (bucketInfo)
                {
                    if (!entry.IsActive)
                    {
                        return false;
                    }

                    oldBucket = bucketInfo.NewBucket;
                    bucketInfo.NewBucket = newBucket;
                    bucketInfo.OldBucket = oldBucket;

                    // only set x and y of the object if it's not walking - the Walker sets these coordinates!
                    if (moveType != MoveType.Walk)
                    {
                        obj.Position = target;
                    }
                }
            }
            else
            {
                oldBucket = this.Map[oldPosition];
                if (moveType != MoveType.Walk)
                {
                    obj.Position = target;
                }
            }

            if (oldBucket is not null)
            {
                await oldBucket.RemoveAsync(obj, isStillOnMap).ConfigureAwait(false);
            }

            return await newBucket.AddAsync(obj, isStillOnMap).ConfigureAwait(false);
        }
    }
}