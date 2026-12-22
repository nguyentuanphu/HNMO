// <copyright file="IMapEventStateUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.GameLogic.Views;

/// <summary>
/// Shows whether an event is running on the map.
/// </summary>
public interface IMapEventStateUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows that an event has started or ended.</summary>
    /// <param name="enabled">If set to <c>true</c>, the event is running.</param>
    /// <param name="mapEventType">The event.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStateAsync(bool enabled, MapEventType mapEventType);
}
