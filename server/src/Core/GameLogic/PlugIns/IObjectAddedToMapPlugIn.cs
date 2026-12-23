// <copyright file="IObjectAddedToMapPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when something has come to a map.</summary>
[Guid("8EE3E80E-C8FD-4857-B8C6-C7CFFC8DA702")]
[PlugInPoint("Object added to map", "Is called when something has come to a map.")]
public interface IObjectAddedToMapPlugIn
{
    /// <summary>Is called after something has come to a map.</summary>
    /// <param name="map">The map.</param>
    /// <param name="addedObject">What has come.</param>
    /// <returns>The task.</returns>
    ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject);
}
