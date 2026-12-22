// <copyright file="AreaChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A change on a map which has already happened, but which the observers don't know yet.
/// </summary>
/// <param name="bucket">The bucket where the object is now, or where it was at last if it was removed.</param>
/// <param name="show">Shows the change to the observers.</param>
public sealed class AreaChange(Bucket<ILocateable> bucket, Func<ValueTask> show)
{
    /// <summary>Gets the bucket where the object is now, or where it was at last if it was removed.</summary>
    public Bucket<ILocateable> Bucket { get; } = bucket;

    /// <summary>Shows the change to the observers. Call it once, and without holding a lock.</summary>
    /// <returns>A task which ends when the objects know who sees them. It doesn't wait for clients.</returns>
    public ValueTask ShowAsync() => show();
}
