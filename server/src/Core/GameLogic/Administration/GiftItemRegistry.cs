// <copyright file="GiftItemRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Collections.Concurrent;
using HNMO.DataModel.Entities;

/// <summary>Tracks item serials bound to their receiving account by delegated GM creation or bound grants.</summary>
public sealed class GiftItemRegistry
{
    private readonly ConcurrentDictionary<Guid, byte> _boundSerials = new();

    /// <summary>Gets the shared process-wide registry instance.</summary>
    public static GiftItemRegistry Instance { get; } = new();

    /// <summary>Marks <paramref name="serial"/> as bound when non-empty.</summary>
    /// <param name="serial">The item serial.</param>
    public void MarkBound(Guid serial)
    {
        if (serial != Guid.Empty)
        {
            this._boundSerials[serial] = 1;
        }
    }

    /// <summary>Marks <paramref name="item"/> as bound using its <see cref="Item.Serial"/>.</summary>
    /// <param name="item">The item.</param>
    public void Bind(Item item)
    {
        var serial = item.EnsureSerial();
        this._boundSerials[serial] = 1;
    }

    /// <summary>Returns whether <paramref name="serial"/> is registered as bound.</summary>
    /// <param name="serial">The item serial.</param>
    /// <returns><c>true</c> if bound.</returns>
    public bool IsBound(Guid serial)
        => serial != Guid.Empty && this._boundSerials.ContainsKey(serial);

    /// <summary>Returns whether <paramref name="item"/> is registered as bound.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if bound.</returns>
    public bool IsBound(Item? item)
        => item?.Serial is { } serial && this.IsBound(serial);

    /// <summary>Removes <paramref name="item"/> from the bound registry unless it is time-limited.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if removed; <c>false</c> if time-limited, empty, or not present.</returns>
    public bool TryUnbind(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.ExpiresAtUtc is not null || item.Serial is not { } serial || serial == Guid.Empty)
        {
            return false;
        }

        return this._boundSerials.TryRemove(serial, out _);
    }

    /// <summary>Clears all entries (for isolated unit tests).</summary>
    internal void Clear() => this._boundSerials.Clear();
}
