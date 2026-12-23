// <copyright file="IObjectRemovedFromMapPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when something has left a map.</summary>
[Guid("400CF19E-8EC2-49F0-80A1-F6E89ADD26DC")]
[PlugInPoint("Object removed from map", "Is called when something has left a map.")]
public interface IObjectRemovedFromMapPlugIn
{
    /// <summary>Is called after something has left a map.</summary>
    /// <param name="map">The map.</param>
    /// <param name="removedObject">What has left.</param>
    /// <returns>The task.</returns>
    ValueTask ObjectRemovedFromMapAsync(GameMap map, ILocateable removedObject);
}
