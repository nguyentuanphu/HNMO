// <copyright file="IMiniGameEntranceOpenedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;

/// <summary>Is called once for each running mini game, when players can enter it.</summary>
[Guid("52AC710D-905B-497C-B820-1C9D022AAE3D")]
[PlugInPoint("The entrance of a mini game was opened", "Is called when the entrance of a mini game was opened.")]
public interface IMiniGameEntranceOpenedPlugIn
{
    /// <summary>Is called once for each running mini game, when players can enter it.</summary>
    /// <param name="miniGame">The mini game.</param>
    /// <returns>The task.</returns>
    ValueTask MiniGameEntranceOpenedAsync(MiniGameContext miniGame);
}
