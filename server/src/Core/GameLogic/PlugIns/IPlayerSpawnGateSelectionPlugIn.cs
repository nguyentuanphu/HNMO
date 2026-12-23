// <copyright file="IPlayerSpawnGateSelectionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Selects where a dead player comes back.</summary>
/// <remarks>Unconfirmed: the names and the parameters.</remarks>
[Guid("9E5A0B4C-6D71-4E28-9F2A-1D3B7C8E0A56")]
[PlugInPoint("Player spawn gate selection", "Is called when a dead player comes back, to select another place.")]
public interface IPlayerSpawnGateSelectionPlugIn
{
    /// <summary>Is called before a dead player comes back.</summary>
    /// <param name="player">The player.</param>
    /// <param name="args">The place.</param>
    /// <returns>The task.</returns>
    ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args);
}
