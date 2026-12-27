// <copyright file="MapController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>Observer and JS resynchronization controller for a live map viewer (§2.2, §4.1).</summary>
public sealed class MapController : IMapController, ILocateable, IWorldObserver, ISupportIdUpdate
{
    /// <summary>Observed view range covering the entire 256x256 map.</summary>
    public const int InfoRange = 255;

    private static readonly TimeSpan ResyncDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ResyncSettleTimeout = TimeSpan.FromSeconds(5);

    private readonly IObservableGameServer _server;
    private readonly Guid _mapId;
    private readonly string _containerIdentifier;
    private readonly string _worldAccessor;
    private readonly JsInteropQueue _jsQueue;
    private readonly IJSRuntime _jsRuntime;
    private readonly CircuitConnectionState _connectionState;
    private readonly ILogger<MapController> _logger;
    private readonly ConcurrentDictionary<ushort, Player> _players = new();
    private readonly SemaphoreSlim _resyncLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();

    private int _disposed;
    private Task _activeResync = Task.CompletedTask;

    /// <summary>Initializes a new instance of the <see cref="MapController"/> class.</summary>
    /// <param name="server">The observable game server.</param>
    /// <param name="mapId">The map ID.</param>
    /// <param name="containerIdentifier">The DOM container identifier.</param>
    /// <param name="appId">The browser JS app identifier.</param>
    /// <param name="jsRuntime">The underlying JS runtime.</param>
    /// <param name="connectionState">The circuit connection state.</param>
    /// <param name="logger">The logger.</param>
    public MapController(
        IObservableGameServer server,
        Guid mapId,
        string containerIdentifier,
        string appId,
        IJSRuntime jsRuntime,
        CircuitConnectionState connectionState,
        ILogger<MapController> logger)
    {
        this._server = server;
        this._mapId = mapId;
        this._containerIdentifier = containerIdentifier;
        this._worldAccessor = $"window.{appId}.world";
        this._jsRuntime = jsRuntime;
        this._connectionState = connectionState;
        this._logger = logger;
        this._jsQueue = new JsInteropQueue(jsRuntime, connectionState);
        this.ViewPlugIns = new CustomPlugInContainer<IViewPlugIn>();

        this._connectionState.ConnectionRestored += this.OnConnectionRestored;
        this._jsQueue.ResynchronizationRequired += this.OnResynchronizationRequired;
    }

    /// <inheritdoc />
    public ushort Id { get; set; }

    /// <inheritdoc />
    public Point Position { get; set; } = new(128, 128);

    /// <inheritdoc />
    public GameMap? CurrentMap { get; set; }

    /// <inheritdoc />
    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns { get; }

    /// <inheritdoc />
    public IReadOnlyCollection<Player> Players => (IReadOnlyCollection<Player>)this._players.Values;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._connectionState.ConnectionRestored -= this.OnConnectionRestored;
        this._jsQueue.ResynchronizationRequired -= this.OnResynchronizationRequired;
        await this._cts.CancelAsync().ConfigureAwait(false);

        try
        {
            await this._activeResync.WaitAsync(ResyncSettleTimeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            this._logger.LogDebug(ex, "Resync did not settle within timeout during MapController disposal.");
        }

        try
        {
            if (this.Id != 0)
            {
                await this._server.UnregisterMapObserverAsync(this._mapId, this.Id).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogDebug(ex, "Failed to unregister map observer during disposal.");
        }

        await this._jsQueue.DisposeAsync().ConfigureAwait(false);

        try
        {
            await this._jsRuntime.InvokeVoidAsync("DisposeMap", this._containerIdentifier).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JSDisconnectedException or ObjectDisposedException or OperationCanceledException)
        {
            this._logger.LogDebug(ex, "Ignored DisposeMap failure during circuit teardown.");
        }

        this._resyncLock.Dispose();
        this._cts.Dispose();
    }

    /// <summary>Tracks an observed player for UI lists.</summary>
    /// <param name="player">The player.</param>
    internal void TrackPlayer(Player player) => this._players[player.Id] = player;

    /// <summary>Stops tracking an observed player.</summary>
    /// <param name="playerId">The player ID.</param>
    internal void UntrackPlayer(ushort playerId) => this._players.TryRemove(playerId, out _);

    private void OnConnectionRestored(object? sender, EventArgs e)
        => this.ScheduleResync("reconnected");

    private void OnResynchronizationRequired()
        => this.ScheduleResync("fell behind");

    private void ScheduleResync(string reason)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        this._activeResync = Task.Run(() => this.ResyncAsync(reason), this._cts.Token);
    }

    private async Task ResyncAsync(string reason)
    {
        try
        {
            await Task.Delay(ResyncDelay, this._cts.Token).ConfigureAwait(false);
            await this._resyncLock.WaitAsync(this._cts.Token).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref this._disposed) != 0 || !this._connectionState.IsConnected)
                {
                    return;
                }

                this._logger.LogDebug("Resynchronizing live map {MapId} ({Reason}).", this._mapId, reason);
                if (this.Id != 0)
                {
                    await this._server.UnregisterMapObserverAsync(this._mapId, this.Id).ConfigureAwait(false);
                }

                this._players.Clear();
                this._jsQueue.DiscardPending();
                await this._jsQueue.InvokeVoidAsync($"{this._worldAccessor}.clear", this._cts.Token).ConfigureAwait(false);
                await this._server.RegisterMapObserverAsync(this._mapId, this).ConfigureAwait(false);
            }
            finally
            {
                this._resyncLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Failed to resynchronize live map {MapId}.", this._mapId);
        }
    }
}
