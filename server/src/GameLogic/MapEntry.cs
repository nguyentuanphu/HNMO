// <copyright file="MapEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// One stay of an object on a map: it begins when the object is added to the map and ends when it's removed.
/// A move belongs to the stay in which it began, so it can't put the object back after the object left,
/// also not when the object came back to the same map meanwhile.
/// </summary>
public sealed class MapEntry
{
    private volatile bool _isEnded;

    /// <summary>
    /// Initializes a new instance of the <see cref="MapEntry"/> class.
    /// </summary>
    /// <param name="owner">The owner, which manages the objects of the map.</param>
    internal MapEntry(object owner)
    {
        this.Owner = owner;
    }

    /// <summary>
    /// Gets a value indicating whether the object is still on the map since this entry.
    /// </summary>
    public bool IsActive => !this._isEnded;

    /// <summary>
    /// Gets the owner, which manages the objects of the map.
    /// </summary>
    internal object Owner { get; }

    /// <summary>
    /// Gets the lock which must be held to change the zones of the object together with this entry.
    /// </summary>
    internal object SyncRoot { get; } = new();

    /// <summary>
    /// Ends the stay.
    /// </summary>
    internal void End() => this._isEnded = true;
}
