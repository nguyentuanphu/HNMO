// <copyright file="ICastleSiegeMachineInterfacePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Opens the dialog of a siege machine.</summary>
public interface ICastleSiegeMachineInterfacePlugIn : IViewPlugIn
{
    /// <summary>Opens the dialog.</summary>
    /// <param name="success">If set to <c>true</c>, the player can use the machine.</param>
    /// <param name="machineType">The kind of machine.</param>
    /// <param name="machineId">The number of the machine on the map.</param>
    /// <returns>The task.</returns>
    ValueTask ShowMachineInterfaceAsync(bool success, CastleSiegeMachineType machineType, ushort machineId);
}
