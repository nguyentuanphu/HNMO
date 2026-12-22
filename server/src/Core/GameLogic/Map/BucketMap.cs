// <copyright file="BucketMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

/// <summary>
/// All buckets of a map, one for each sector of <see cref="MapSectors"/>.
/// </summary>
/// <typeparam name="T">The type of the things in the buckets.</typeparam>
public sealed class BucketMap<T>
    where T : class
{
    private readonly Bucket<T>[] _buckets = [.. Enumerable.Range(0, MapSectors.SectorsPerSide * MapSectors.SectorsPerSide).Select(x => new Bucket<T>(x))];

    /// <summary>Gets the bucket of a tile.</summary>
    /// <param name="point">The tile.</param>
    /// <returns>The bucket.</returns>
    public Bucket<T> this[Point point] => this._buckets[MapSectors.GetIndex(point)];

    /// <summary>Gets the buckets which a square around a tile touches.</summary>
    /// <param name="point">The tile in the center.</param>
    /// <param name="range">The number of tiles in each direction.</param>
    /// <returns>The buckets, in ascending order.</returns>
    public IEnumerable<Bucket<T>> GetBucketsInRange(Point point, int range) => MapSectors.GetIndicesInRange(point, range).Select(x => this._buckets[x]);
}
