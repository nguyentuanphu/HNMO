// <copyright file="IMiniGameEndedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;

/// <summary>Is called when the winner is known and the rewards were given.</summary>
[Guid("FFB2B5E3-DF02-43FB-A713-7FAB7EDFEE0A")]
[PlugInPoint("A mini game has ended", "Is called when a mini game has ended.")]
public interface IMiniGameEndedPlugIn
{
    /// <summary>Is called when the winner is known and the rewards were given.</summary>
    /// <param name="miniGame">The mini game.</param>
    /// <param name="winner">Who has won, if somebody has.</param>
    /// <param name="finishers">Who is still there.</param>
    /// <returns>The task.</returns>
    ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers);
}
