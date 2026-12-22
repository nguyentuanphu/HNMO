// <copyright file="IWorldObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Core.PlugIns;

/// <summary>
/// Somebody who gets to see a part of the world, usually a player.
/// </summary>
public interface IWorldObserver
{
    /// <summary>Gets the views which show the world to them.</summary>
    ICustomPlugInContainer<IViewPlugIn> ViewPlugIns { get; }
}
