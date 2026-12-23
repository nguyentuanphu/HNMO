// <copyright file="INpcTalkStartedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Is called when a player begins to talk to an NPC.</summary>
[Guid("3F7C2A90-6B1E-4D58-9A24-E81C05B7D3F6")]
[PlugInPoint("NPC talk started", "Is called when a player begins to talk to an NPC, before anything is shown.")]
public interface INpcTalkStartedPlugIn
{
    /// <summary>Is called when the dialog has begun.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC.</param>
    /// <returns>The task.</returns>
    ValueTask NpcTalkStartedAsync(Player player, NonPlayerCharacter npc);
}
