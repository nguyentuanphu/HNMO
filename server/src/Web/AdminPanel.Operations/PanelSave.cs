// <copyright file="PanelSave.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;

/// <summary>One save of an admin page: every plug-in which it changed, with the state before and after.</summary>
/// <param name="page">The route of the page.</param>
public sealed class PanelSave(string page)
{
    private readonly Lock _lock = new();
    private readonly List<PanelPlugInChange> _changes = [];

    /// <summary>Gets the route of the page.</summary>
    public string Page { get; } = page;

    /// <summary>Gets the time of the save.</summary>
    public DateTime AtUtc { get; } = DateTime.UtcNow;

    /// <summary>Gets what was changed, one entry for each plug-in.</summary>
    public IReadOnlyList<PanelPlugInChange> Changes
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._changes];
            }
        }
    }

    /// <summary>Adds a change; the settings and the switch of a plug-in are written one after the other and count as one.</summary>
    /// <param name="pluginId">The plug-in.</param>
    /// <param name="before">The state before.</param>
    /// <param name="after">The state after.</param>
    internal void Add(Guid pluginId, PanelPlugInState before, PanelPlugInState after)
    {
        lock (this._lock)
        {
            var index = this._changes.FindIndex(change => change.PluginId == pluginId);
            if (index < 0)
            {
                this._changes.Add(new PanelPlugInChange(pluginId, before, after));
            }
            else
            {
                // Something else wrote in between: only what comes after it belongs to this save.
                this._changes[index] = new PanelPlugInChange(pluginId, this._changes[index].After == before ? this._changes[index].Before : before, after);
            }

            this._changes.RemoveAll(change => change.Before == change.After);
        }
    }
}
