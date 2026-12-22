// <copyright file="IBucketMapObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An observer who sees the buckets of a map around them.
/// </summary>
public interface IBucketMapObserver : IWorldObserver
{
    /// <summary>Gets the number of tiles which they see in each direction.</summary>
    int InfoRange { get; }

    /// <summary>Gets the buckets which they see. Only the map changes the list.</summary>
    IList<Bucket<ILocateable>> ObservingBuckets { get; }
}
