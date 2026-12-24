// <copyright file="IPlayerTeleportRestrictionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Pathfinding;

/// <summary>Is asked before a skill teleports a player.</summary>
[Guid("54B6C467-417E-48A4-A3F2-C2345E8BCA29")]
[PlugInPoint("Player teleport restriction", "Is asked before a skill teleports a player, which can be prevented.")]
public interface IPlayerTeleportRestrictionPlugIn
{
    /// <summary>Is asked before the skill costs anything.</summary>
    /// <param name="player">The player who would be moved.</param>
    /// <param name="target">The place.</param>
    /// <param name="args">If it's cancelled, the player stays.</param>
    /// <remarks>Unconfirmed: the parameters, and that it's only asked for the two teleport skills.</remarks>
    void PlayerTeleporting(Player player, Point target, CancelEventArgs args);
}
