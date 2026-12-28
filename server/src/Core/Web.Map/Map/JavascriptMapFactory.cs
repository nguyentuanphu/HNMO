// <copyright file="JavascriptMapFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>Creates Three.js/TWEEN live map instances and their <see cref="MapController"/> (§2.2).</summary>
public sealed class JavascriptMapFactory(
    IJSRuntime jsRuntime,
    CircuitConnectionState connectionState,
    ILogger<MapController> logger) : IMapFactory
{
    /// <inheritdoc />
    public string GetMapContainerIdentifier(int serverId, Guid mapId)
        => $"map_{serverId}_{mapId:N}";

    /// <inheritdoc />
    public async ValueTask<IMapController> CreateMapAsync(IObservableGameServer server, Guid mapId)
    {
        ArgumentNullException.ThrowIfNull(server);
        var containerId = this.GetMapContainerIdentifier(server.Id, mapId);
        var appId = $"{containerId}_app";

        await jsRuntime.InvokeVoidAsync("CreateMap", server.Id, mapId, containerId, appId).ConfigureAwait(false);
        var controller = new MapController(server, mapId, containerId, appId, jsRuntime, connectionState, logger);
        await server.RegisterMapObserverAsync(mapId, controller).ConfigureAwait(false);
        return controller;
    }
}
