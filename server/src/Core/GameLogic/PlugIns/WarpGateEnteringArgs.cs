// <copyright file="WarpGateEnteringArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.DataModel.Configuration;

/// <summary>A player who wants to go to another map.</summary>
/// <param name="player">The player.</param>
/// <param name="gate">Where the player would arrive.</param>
public class WarpGateEnteringArgs(Player player, ExitGate gate) : CancelEventArgs
{
    /// <summary>Gets the player.</summary>
    public Player Player { get; } = player;

    /// <summary>Gets the gate where the player would arrive.</summary>
    public ExitGate Gate { get; } = gate;
}
