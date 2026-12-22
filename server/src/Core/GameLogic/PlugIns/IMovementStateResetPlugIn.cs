// <copyright file="IMovementStateResetPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when a refused walk puts the client back.</summary>
/// <remarks>Unconfirmed: the parameters, the id and the texts of the plug-in point.</remarks>
[Guid("F1F0B0D4-8D8A-4B5C-A3C5-0F2C8E3D9B26")]
[PlugInPoint("Movement state reset", "Is called when the walk of a player was refused.")]
public interface IMovementStateResetPlugIn
{
    /// <summary>Forgets what was collected about the walk of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask ResetMovementStateAsync(Player player);
}
