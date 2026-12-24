// <copyright file="IPlayerStateChangingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is asked before the state of a player changes.</summary>
[Guid("DF9A11EE-6494-48BD-9B04-9413A24DF0D7")]
[PlugInPoint("Player state changing", "Is asked before the state of a player changes, which can be prevented.")]
public interface IPlayerStateChangingPlugIn
{
    /// <summary>Is asked before a change. The player waits for it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="args">The states. If it's cancelled, the state stays as it is.</param>
    /// <remarks>Unconfirmed: the name and the parameters.</remarks>
    void PlayerStateChanging(Player player, StateChangingEventArgs args);
}
