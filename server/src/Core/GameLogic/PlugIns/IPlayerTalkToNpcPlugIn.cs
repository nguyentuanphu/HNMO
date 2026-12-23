// <copyright file="IPlayerTalkToNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Can answer instead of the usual window of an NPC.</summary>
[Guid("95E5446D-10D9-4399-BF98-D32808D2BBD1")]
[PlugInPoint("Player talks to NPC", "Is called when a player talks to an NPC, and can answer instead of its usual window.")]
public interface IPlayerTalkToNpcPlugIn
{
    /// <summary>Is called after <see cref="INpcTalkStartedPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC.</param>
    /// <param name="eventArgs">Says whether the usual window is still needed.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs);
}
