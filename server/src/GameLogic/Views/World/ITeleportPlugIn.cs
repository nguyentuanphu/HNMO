// <copyright file="ITeleportPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.Pathfinding;

/// <summary>
/// Interface of a view whose implementation informs about a teleport action of the current player.
/// </summary>
public interface ITeleportPlugIn : IViewPlugIn
{
    /// <summary>
    /// Will be called when the player teleported or failed to teleport to another location of the same map.
    /// </summary>
    /// <param name="position">The position of the player on the map which is sent to the client.</param>
    ValueTask ShowTeleportedAsync(Point position);
}