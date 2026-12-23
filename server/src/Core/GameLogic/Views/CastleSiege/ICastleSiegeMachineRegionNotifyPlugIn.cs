// <copyright file="ICastleSiegeMachineRegionNotifyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.Pathfinding;

/// <summary>Warns of the shot of a siege machine.</summary>
public interface ICastleSiegeMachineRegionNotifyPlugIn : IViewPlugIn
{
    /// <summary>Shows where a shot comes down.</summary>
    /// <param name="machineType">The kind of machine.</param>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMachineRegionAsync(CastleSiegeMachineType machineType, Point target);
}
