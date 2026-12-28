// <copyright file="INavigationHistory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Abstraction for tracking recently visited Admin Panel pages.</summary>
public interface INavigationHistory
{
    /// <summary>Occurs when the history stack changes.</summary>
    event Action? Changed;

    /// <summary>Gets the recorded navigation entries.</summary>
    IReadOnlyList<HistoryEntry> Entries { get; }

    /// <summary>Records a navigation to <paramref name="uri"/> with <paramref name="title"/>.</summary>
    /// <param name="uri">The URI.</param>
    /// <param name="title">The page title.</param>
    void Push(string uri, string title);
}
