// <copyright file="IPlayerStateChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when the state of a player has changed.</summary>
[Guid("7AB20179-753F-423C-94F7-16DB03D4D046")]
[PlugInPoint("Player state changed", "Is called when the state of a player has changed.")]
public interface IPlayerStateChangedPlugIn
{
    /// <summary>Is called after the state of a player has changed.</summary>
    /// <param name="player">The player.</param>
    /// <param name="previousState">The state before.</param>
    /// <param name="currentState">The state now.</param>
    /// <returns>The task. The player doesn't wait for it.</returns>
    /// <remarks>Unconfirmed: the name and the parameters.</remarks>
    ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState);
}
