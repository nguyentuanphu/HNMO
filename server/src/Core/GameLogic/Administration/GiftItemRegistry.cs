// <copyright file="GiftItemRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;

/// <summary>Tracks item serials bound to their receiving account by delegated GM creation or bound grants, optionally backed by <see cref="IHnmoStateStore"/>.</summary>
public sealed class GiftItemRegistry
{
    /// <summary>Default section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "giftBoundItems";

    private static GiftItemRegistry _instance = new();

    private readonly ConcurrentDictionary<Guid, byte> _boundSerials = new();
    private readonly IHnmoStateStore? _stateStore;
    private readonly string? _fileName;
    private readonly Lock _persistGate = new();

    /// <summary>Initializes a new in-memory <see cref="GiftItemRegistry"/> instance.</summary>
    public GiftItemRegistry()
        : this(null, null)
    {
    }

    /// <summary>Initializes a new <see cref="GiftItemRegistry"/> instance optionally persisted via <paramref name="stateStore"/>.</summary>
    /// <param name="stateStore">Optional backing state store; when <c>null</c> or <paramref name="fileName"/> is blank, operates in memory only.</param>
    /// <param name="fileName">Optional state file name or rooted path.</param>
    public GiftItemRegistry(IHnmoStateStore? stateStore, string? fileName)
    {
        this._stateStore = stateStore;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName;
        this.LoadFromStore();
    }

    /// <summary>Gets the shared process-wide registry instance.</summary>
    public static GiftItemRegistry Instance => Volatile.Read(ref _instance);

    /// <summary>Installs the default process-wide registry instance during host startup.</summary>
    /// <param name="registry">The registry instance to use as default.</param>
    public static void ConfigureDefault(GiftItemRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        Volatile.Write(ref _instance, registry);
    }

    /// <summary>Creates a persistent <see cref="GiftItemRegistry"/> backed by <see cref="HnmoStateStore"/>.</summary>
    /// <param name="fileName">The state file name or path.</param>
    /// <param name="stateStore">Optional custom state store; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    /// <returns>The hydrated persistent registry.</returns>
    public static GiftItemRegistry CreatePersistent(string fileName = HnmoSaveFolder.DefaultStateFileName, IHnmoStateStore? stateStore = null)
        => new(stateStore ?? HnmoStateStore.Shared, fileName);

    /// <summary>Marks <paramref name="serial"/> as bound when non-empty.</summary>
    /// <param name="serial">The item serial.</param>
    public void MarkBound(Guid serial)
    {
        if (serial != Guid.Empty && this._boundSerials.TryAdd(serial, 1))
        {
            this.PersistToStore();
        }
    }

    /// <summary>Marks all non-empty <paramref name="serials"/> not already present as bound, persisting once when at least one new serial is added.</summary>
    /// <param name="serials">The item serials to mark bound.</param>
    /// <returns>The number of newly added serials.</returns>
    public int MarkBoundRange(IEnumerable<Guid> serials)
    {
        ArgumentNullException.ThrowIfNull(serials);
        var added = 0;
        foreach (var serial in serials)
        {
            if (serial != Guid.Empty && this._boundSerials.TryAdd(serial, 1))
            {
                added++;
            }
        }

        if (added > 0)
        {
            this.PersistToStore();
        }

        return added;
    }

    /// <summary>Marks <paramref name="item"/> as bound using its <see cref="Item.Serial"/>.</summary>
    /// <param name="item">The item.</param>
    public void Bind(Item item)
    {
        var serial = item.EnsureSerial();
        if (this._boundSerials.TryAdd(serial, 1))
        {
            this.PersistToStore();
        }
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

        if (this._boundSerials.TryRemove(serial, out _))
        {
            this.PersistToStore();
            return true;
        }

        return false;
    }

    /// <summary>Clears all entries (for isolated unit tests).</summary>
    internal void Clear()
    {
        this._boundSerials.Clear();
        this.PersistToStore();
    }

    private void LoadFromStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        var snapshot = this._stateStore.Read<PersistedState>(this._fileName, SectionKey);
        if (snapshot is null)
        {
            return;
        }

        foreach (var serial in snapshot.BoundSerials)
        {
            if (serial != Guid.Empty)
            {
                this._boundSerials[serial] = 1;
            }
        }
    }

    private void PersistToStore()
    {
        if (this._stateStore is null || this._fileName is null)
        {
            return;
        }

        lock (this._persistGate)
        {
            var serials = this._boundSerials.Keys.OrderBy(x => x).ToList();
            this._stateStore.Update<PersistedState>(
                this._fileName,
                SectionKey,
                _ => new PersistedState { BoundSerials = serials });
        }
    }

    private sealed class PersistedState
    {
        public List<Guid> BoundSerials { get; set; } = [];
    }
}
