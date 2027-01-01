// <copyright file="StoreSearchResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.StoreSearch;

/// <summary>Structured result returned by in-game personal store search and bulletin board open.</summary>
public sealed class StoreSearchResult
{
    /// <summary>Gets a value indicating whether the request succeeded.</summary>
    public bool Ok { get; init; }

    /// <summary>Gets the echoed cleaned and trimmed search query.</summary>
    public string Query { get; init; } = string.Empty;

    /// <summary>Gets the optional error code when <see cref="Ok"/> is <c>false</c>.</summary>
    public string? Error { get; init; }

    /// <summary>Gets the optional localized EN/VI prompt, wait notice, or partial-scan hint.</summary>
    public string? Message { get; init; }

    /// <summary>Gets the total number of matching items found before the 50-entry cap.</summary>
    public int Total { get; init; }

    /// <summary>Gets a value indicating whether scanning stopped early at the 5,000-item cap.</summary>
    public bool Partial { get; init; }

    /// <summary>Gets a value indicating whether <see cref="Entries"/> was capped at 50 items.</summary>
    public bool Truncated { get; init; }

    /// <summary>Gets the number of returned entries.</summary>
    public int Count => this.Entries.Count;

    /// <summary>Gets the ordered result entries (capped at 50).</summary>
    public IReadOnlyList<StoreSearchEntry> Entries { get; init; } = [];

    /// <summary>Gets the same list as <see cref="Entries"/> for wire compatibility with existing clients.</summary>
    public IReadOnlyList<StoreSearchEntry> Items => this.Entries;
}
