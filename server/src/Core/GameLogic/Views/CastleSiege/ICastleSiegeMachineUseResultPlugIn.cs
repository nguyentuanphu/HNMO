// <copyright file="ICastleSiegeMachineUseResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

using HNMO.Pathfinding;

/// <summary>Shows whether a siege machine has fired.</summary>
public interface ICastleSiegeMachineUseResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="success">If set to <c>true</c>, it has fired.</param>
    /// <param name="machineId">The number of the machine on the map.</param>
    /// <param name="machineType">The kind of machine.</param>
    /// <param name="target">The place at which it was fired.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMachineUseResultAsync(bool success, ushort machineId, CastleSiegeMachineType machineType, Point target);
}
