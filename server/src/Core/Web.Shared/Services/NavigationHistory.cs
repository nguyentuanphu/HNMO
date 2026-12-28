// <copyright file="NavigationHistory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Tracks recently visited pages for breadcrumb and back navigation.</summary>
public sealed class NavigationHistory : INavigationHistory
{
    private readonly List<HistoryEntry> _entries = [];

    /// <summary>Occurs when the history stack changes.</summary>
    public event Action? Changed;

    /// <summary>Gets the recorded navigation entries.</summary>
    public IReadOnlyList<HistoryEntry> Entries => this._entries;

    /// <summary>Records a navigation to <paramref name="uri"/> with <paramref name="title"/>.</summary>
    /// <param name="uri">The URI.</param>
    /// <param name="title">The page title.</param>
    public void Push(string uri, string title)
    {
        if (this._entries.Count > 0 && string.Equals(this._entries[^1].Uri, uri, StringComparison.Ordinal))
        {
            this._entries[^1] = new HistoryEntry(uri, title);
        }
        else
        {
            this._entries.Add(new HistoryEntry(uri, title));
        }

        this.Changed?.Invoke();
    }

    /// <summary>Clears all recorded entries.</summary>
    public void Clear()
    {
        this._entries.Clear();
        this.Changed?.Invoke();
    }
}
