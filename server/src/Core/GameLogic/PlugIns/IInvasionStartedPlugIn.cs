// <copyright file="IInvasionStartedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when an invasion has begun.</summary>
/// <remarks>Unconfirmed: the parameters.</remarks>
[Guid("027BE944-C349-4538-9FE7-7097337CE878")]
[PlugInPoint("An invasion has begun", "Is called when an invasion has begun.")]
public interface IInvasionStartedPlugIn
{
    /// <summary>Is called when an invasion has begun.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="invasionName">The name of the invasion.</param>
    /// <param name="mapName">The names of the announced maps; <c>null</c> without any.</param>
    /// <returns>The task.</returns>
    ValueTask InvasionStartedAsync(IGameContext gameContext, string invasionName, string? mapName);
}
