// <copyright file="AppearanceCache.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Entities;

/// <summary>Keeps the bytes of how characters look, as long as somebody knows these characters.</summary>
internal sealed class AppearanceCache
{
    private readonly ConditionalWeakTable<IAppearanceData, Entry> _entries = [];

    /// <summary>Writes the kept bytes of a character, or new ones.</summary>
    /// <param name="target">Where they are written, with the right size.</param>
    /// <param name="appearance">How the character looks.</param>
    /// <param name="write">Writes new ones.</param>
    /// <remarks>
    /// When the character changes while its bytes are written, its entry is already gone when they come into it, so that they are
    /// not used again.
    /// </remarks>
    public void Write(Span<byte> target, IAppearanceData appearance, Action<Span<byte>, IAppearanceData> write)
    {
        if (this._entries.TryGetValue(appearance, out var entry) && entry.Data is { } data)
        {
            data.CopyTo(target);
            return;
        }

        if (entry is null)
        {
            entry = new();
            if (this._entries.TryAdd(appearance, entry))
            {
                appearance.AppearanceChanged += this.OnAppearanceChanged;
            }
        }

        write(target, appearance);
        entry.Data = target.ToArray();
    }

    /// <summary>Forgets the bytes of a character.</summary>
    /// <param name="appearance">How the character looks.</param>
    public void Remove(IAppearanceData appearance)
    {
        appearance.AppearanceChanged -= this.OnAppearanceChanged;
        this._entries.Remove(appearance);
    }

    private void OnAppearanceChanged(object? sender, EventArgs e)
    {
        if (sender is IAppearanceData appearance)
        {
            this.Remove(appearance);
        }
    }

    private sealed class Entry
    {
        private volatile byte[]? _data;

        public byte[]? Data
        {
            get => this._data;
            set => this._data = value;
        }
    }
}
