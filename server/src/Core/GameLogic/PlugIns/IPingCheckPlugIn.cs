// <copyright file="IPingCheckPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called when a client reports its time and speed, to find clients which run too fast.</summary>
[Guid("B3A4C5D6-E7F8-4A9B-8C0D-1E2F3A4B5C6D")]
[PlugInPoint("Ping check", "Is called when a client reports its time and attack speed.")]
public interface IPingCheckPlugIn
{
    /// <summary>Checks the report of a client. The plug-in itself disconnects the player, if it has to.</summary>
    /// <param name="player">The player.</param>
    /// <param name="tickCount">The time of the client in milliseconds.</param>
    /// <param name="attackSpeed">The attack speed which the client uses.</param>
    /// <returns>The task.</returns>
    ValueTask PingCheatCheckAsync(Player player, uint tickCount, ushort attackSpeed);
}
