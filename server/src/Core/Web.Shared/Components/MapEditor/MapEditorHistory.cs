// <copyright file="MapEditorHistory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.MapEditor;

/// <summary>Bounded LIFO undo stack (50 steps) for the 2D <c>MapEditor</c> (§4.3).</summary>
public sealed class MapEditorHistory
{
    /// <summary>Maximum retained undo steps.</summary>
    public const int MaxUndoSteps = 50;

    private readonly List<UndoEntry> _entries = [];

    /// <summary>Gets the number of available undo steps.</summary>
    public int Count => this._entries.Count;

    /// <summary>Pushes an undo step, evicting the oldest entry at index 0 when exceeding <see cref="MaxUndoSteps"/>.</summary>
    /// <param name="target">The edited target object.</param>
    /// <param name="undoAction">The action restoring prior state.</param>
    public void Push(object target, Action undoAction)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(undoAction);

        if (this._entries.Count >= MaxUndoSteps)
        {
            this._entries.RemoveAt(0);
        }

        this._entries.Add(new UndoEntry(target, undoAction));
    }

    /// <summary>Pops and executes the most recent undo step.</summary>
    /// <returns><c>true</c> if an undo step was executed.</returns>
    public bool TryUndo()
    {
        if (this._entries.Count == 0)
        {
            return false;
        }

        var last = this._entries[^1];
        this._entries.RemoveAt(this._entries.Count - 1);
        last.UndoAction();
        return true;
    }

    /// <summary>Removes all undo entries associated with <paramref name="target"/> (e.g. cancelled creation draft).</summary>
    /// <param name="target">The target object.</param>
    public void RemoveFor(object target)
    {
        ArgumentNullException.ThrowIfNull(target);
        this._entries.RemoveAll(e => ReferenceEquals(e.Target, target));
    }

    /// <summary>Clears all undo entries.</summary>
    public void Clear() => this._entries.Clear();

    private sealed record UndoEntry(object Target, Action UndoAction);
}
