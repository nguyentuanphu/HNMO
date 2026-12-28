// <copyright file="IConfigurationSearchIndexCache.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Abstraction for cached configuration search indexing (§2.6).</summary>
public interface IConfigurationSearchIndexCache
{
    /// <summary>Gets a value indicating whether the index has been loaded.</summary>
    bool IsLoaded { get; }

    /// <summary>Gets the cached entries.</summary>
    IReadOnlyList<ConfigurationSearchIndexer.ConfigurationSearchEntry> Entries { get; }

    /// <summary>Ensures the search index is built for <paramref name="configuration"/>.</summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task EnsureLoadedAsync(GameConfiguration configuration, CancellationToken cancellationToken = default);

    /// <summary>Searches the cached entries.</summary>
    /// <param name="query">The search query.</param>
    /// <returns>Matching entries.</returns>
    IReadOnlyList<ConfigurationSearchIndexer.ConfigurationSearchEntry> Search(string? query);
}
