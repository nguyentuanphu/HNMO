// <copyright file="PanelSaveHistory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>
/// Remembers the plug-in settings from before the last save of each admin page, so that this save can be undone.
/// It is kept in memory only, because settings can hold secrets, and is forgotten when the server restarts.
/// </summary>
public sealed class PanelSaveHistory
{
    private readonly ConcurrentDictionary<string, PanelSave> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly AsyncLocal<PanelSave?> _current = new();

    /// <summary>Raised when the last save of a page is another one.</summary>
    public event Action? Changed;

    /// <summary>Gets the last save of a page.</summary>
    /// <param name="page">The route of the page.</param>
    /// <returns>The save; <c>null</c> when there is none which can be undone.</returns>
    public PanelSave? LastOf(string page) => this._last.GetValueOrDefault(page);

    /// <summary>Collects every change of plug-in settings until the result is disposed as one save of the page.</summary>
    /// <param name="page">The route of the page.</param>
    /// <returns>Ends the save.</returns>
    public IDisposable Begin(string page)
    {
        var save = new PanelSave(page);
        this._current.Value = save;
        return new Scope(this, save);
    }

    /// <summary>Forgets a save, after it was undone.</summary>
    /// <param name="save">The save.</param>
    public void Forget(PanelSave save)
    {
        if (this._last.TryRemove(KeyValuePair.Create(save.Page, save)))
        {
            this.Changed?.Invoke();
        }
    }

    /// <summary>Adds a written change to the running save, if there is one.</summary>
    /// <param name="pluginId">The plug-in.</param>
    /// <param name="before">The state before.</param>
    /// <param name="after">The written state.</param>
    internal void Record(Guid pluginId, PanelPlugInState before, PanelPlugInState after) => this._current.Value?.Add(pluginId, before, after);

    private sealed class Scope(PanelSaveHistory history, PanelSave save) : IDisposable
    {
        public void Dispose()
        {
            history._current.Value = null;
            if (save.Changes.Count > 0)
            {
                history._last[save.Page] = save;
                history.Changed?.Invoke();
            }
        }
    }
}
