// <copyright file="ICastleSiegeStateChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;

/// <summary>Is called when the castle siege has a new state, by its timetable or by the host.</summary>
[Guid("FD8B1313-F26E-4D12-9A7D-71DAFBB30880")]
[PlugInPoint("Castle siege state changed", "Is called when the castle siege has a new state.")]
public interface ICastleSiegeStateChangedPlugIn
{
    /// <summary>Is called after the change.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="context">The siege with its new state.</param>
    /// <param name="previousState">The state before.</param>
    /// <returns>The task.</returns>
    ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState);
}
