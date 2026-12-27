// <copyright file="ObservableGameServerAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Web.Shared;

/// <summary>Adapts an <see cref="IGameServerContext"/> to <see cref="IObservableGameServer"/> (§2.2).</summary>
public sealed class ObservableGameServerAdapter(IGameServerContext serverContext) : IObservableGameServer, IDisposable
{
    private readonly ObservableCollection<IGameMapInfo> _maps = [];
    private readonly List<GameMapInfoAdapter> _adapters = [];
    private int _disposed;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int Id => serverContext.Id;

    /// <inheritdoc />
    public IList<IGameMapInfo> Maps => this._maps;

    /// <summary>Initializes the observable map list, optionally subscribing to per-map player events.</summary>
    /// <param name="withMapInfos">Whether to populate and subscribe per-map player lists.</param>
    /// <returns>The task.</returns>
    public async ValueTask InitializeAsync(bool withMapInfos = true)
    {
        this._maps.Clear();
        foreach (var adapter in this._adapters)
        {
            adapter.Dispose();
        }

        this._adapters.Clear();
        if (!withMapInfos)
        {
            return;
        }

        foreach (var mapDef in serverContext.Configuration.Maps)
        {
            var map = await serverContext.GetMapAsync(mapDef).ConfigureAwait(false);
            if (map is null)
            {
                continue;
            }

            var adapter = new GameMapInfoAdapter(map, subscribeEvents: true);
            this._adapters.Add(adapter);
            this._maps.Add(adapter);
        }

        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.Maps)));
    }

    /// <inheritdoc />
    public async ValueTask RegisterMapObserverAsync(Guid mapId, ILocateable worldObserver)
    {
        var mapDef = serverContext.Configuration.Maps.FirstOrDefault(m => m.GetId() == mapId);
        if (mapDef is null)
        {
            return;
        }

        var map = await serverContext.GetMapAsync(mapDef).ConfigureAwait(false);
        if (map is not null)
        {
            await map.AddAsync(worldObserver).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask UnregisterMapObserverAsync(Guid mapId, ushort worldObserverId)
    {
        var mapDef = serverContext.Configuration.Maps.FirstOrDefault(m => m.GetId() == mapId);
        if (mapDef is null)
        {
            return;
        }

        var map = await serverContext.GetMapAsync(mapDef).ConfigureAwait(false);
        var observer = map?.GetObject(worldObserverId);
        if (map is not null && observer is not null)
        {
            await map.RemoveAsync(observer).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        foreach (var adapter in this._adapters)
        {
            adapter.Dispose();
        }

        this._adapters.Clear();
    }
}
