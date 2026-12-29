// <copyright file="ConfigurationSearchIndexCache.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Caches the built <see cref="ConfigurationSearchIndexer"/> results (§2.6).</summary>
public sealed class ConfigurationSearchIndexCache : IConfigurationSearchIndexCache, IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConfigurationSearchIndexer _indexer = new();
    private int _disposed;

    /// <summary>Gets a value indicating whether the index has been loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets the cached entries.</summary>
    public IReadOnlyList<ConfigurationSearchIndexer.ConfigurationSearchEntry> Entries => this._indexer.Entries;

    /// <summary>Ensures the search index is built for <paramref name="configuration"/>.</summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task EnsureLoadedAsync(GameConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref this._disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(configuration);
        if (this.IsLoaded)
        {
            return;
        }

        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.IsLoaded)
            {
                return;
            }

            await this._indexer.BuildSearchIndexAsync(configuration, cancellationToken).ConfigureAwait(false);
            this.IsLoaded = true;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Searches the cached entries.</summary>
    /// <param name="query">The search query.</param>
    /// <returns>Matching entries.</returns>
    public IReadOnlyList<ConfigurationSearchIndexer.ConfigurationSearchEntry> Search(string? query)
        => this._indexer.Search(query);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._lock.Dispose();
    }
}
