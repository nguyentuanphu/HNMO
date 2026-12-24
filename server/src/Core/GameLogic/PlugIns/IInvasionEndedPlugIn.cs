// <copyright file="IInvasionEndedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when an invasion has ended.</summary>
/// <remarks>Unconfirmed: the parameters.</remarks>
[Guid("34D3F779-A173-4DCE-A3EA-58AC72274C7E")]
[PlugInPoint("An invasion has ended", "Is called when an invasion has ended.")]
public interface IInvasionEndedPlugIn
{
    /// <summary>Is called when an invasion has ended.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="invasionName">The name of the invasion.</param>
    /// <returns>The task.</returns>
    ValueTask InvasionEndedAsync(IGameContext gameContext, string invasionName);
}
