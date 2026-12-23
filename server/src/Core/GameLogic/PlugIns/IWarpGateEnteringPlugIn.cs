// <copyright file="IWarpGateEnteringPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a player goes to another map through a gate or with the warp list.</summary>
/// <remarks>Unconfirmed: the signature, and that it's called for both ways.</remarks>
[Guid("3F6C2B1E-9A47-4D8B-B5E2-7C0D1A9E4F36")]
[PlugInPoint("Warp gate entering", "Is called before a player goes to another map, which can be prevented.")]
public interface IWarpGateEnteringPlugIn
{
    /// <summary>Is called before the player goes. A plug-in which prevents it tells the reason itself.</summary>
    /// <param name="args">The player and its destination. If it's cancelled, the player stays.</param>
    /// <returns>The task.</returns>
    ValueTask WarpGateEnteringAsync(WarpGateEnteringArgs args);
}
