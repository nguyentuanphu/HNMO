// <copyright file="PlayerConnectedEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using HNMO.GameLogic;

/// <summary>Tells which player has connected.</summary>
/// <param name="player">The player.</param>
public class PlayerConnectedEventArgs(Player player) : EventArgs
{
    /// <summary>Gets the player.</summary>
    public Player ConntectedPlayer { get; } = player;
}
