// <copyright file="NpcTalkEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>What a plug-in answers when a player talks to an NPC.</summary>
public class NpcTalkEventArgs : EventArgs
{
    /// <summary>Gets or sets a value indicating whether a plug-in has answered. Then nothing else is shown.</summary>
    public bool HasBeenHandled { get; set; }

    /// <summary>Gets or sets a value indicating whether the player goes on talking after the answer of the plug-in.</summary>
    public bool LeavesDialogOpen { get; set; }
}
