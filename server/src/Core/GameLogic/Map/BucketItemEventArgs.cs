// <copyright file="BucketItemEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Tells about a thing which came into a bucket or left it.
/// </summary>
/// <typeparam name="T">The type of the thing.</typeparam>
/// <param name="item">The thing.</param>
/// <param name="bucket">The bucket.</param>
/// <param name="number">The number of the thing on the map.</param>
public sealed class BucketItemEventArgs<T>(T item, Bucket<T> bucket, ushort number) : EventArgs
    where T : class
{
    /// <summary>Gets the thing.</summary>
    public T Item { get; } = item;

    /// <summary>Gets the bucket.</summary>
    public Bucket<T> Bucket { get; } = bucket;

    /// <summary>Gets the number which the thing has or had on the map. The thing itself may already have another one.</summary>
    public ushort Number { get; } = number;
}
