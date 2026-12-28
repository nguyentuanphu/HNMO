// <copyright file="IObservableGameServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

using System.ComponentModel;
using HNMO.GameLogic;

/// <summary>Observable game server adapter for the Live Map viewer.</summary>
public interface IObservableGameServer : INotifyPropertyChanged
{
    /// <summary>Gets the server ID.</summary>
    int Id { get; }

    /// <summary>Gets the observable maps.</summary>
    IList<IGameMapInfo> Maps { get; }

    /// <summary>Registers a map observer on <paramref name="mapId"/>.</summary>
    /// <param name="mapId">The map ID.</param>
    /// <param name="worldObserver">The observer.</param>
    /// <returns>The task.</returns>
    ValueTask RegisterMapObserverAsync(Guid mapId, ILocateable worldObserver);

    /// <summary>Unregisters a map observer from <paramref name="mapId"/>.</summary>
    /// <param name="mapId">The map ID.</param>
    /// <param name="worldObserverId">The observer ID.</param>
    /// <returns>The task.</returns>
    ValueTask UnregisterMapObserverAsync(Guid mapId, ushort worldObserverId);
}
