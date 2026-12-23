// <copyright file="IMiniGameStartedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;

/// <summary>Is called when enough players have entered and the game begins.</summary>
[Guid("38D44383-179F-4271-932B-3B83CA3ABCB8")]
[PlugInPoint("A mini game has begun", "Is called when a mini game has begun.")]
public interface IMiniGameStartedPlugIn
{
    /// <summary>Is called when enough players have entered and the game begins.</summary>
    /// <param name="miniGame">The mini game.</param>
    /// <param name="players">Who is there at the beginning.</param>
    /// <returns>The task.</returns>
    ValueTask MiniGameStartedAsync(MiniGameContext miniGame, IReadOnlyCollection<Player> players);
}
