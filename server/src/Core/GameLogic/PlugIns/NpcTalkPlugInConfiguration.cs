// <copyright file="NpcTalkPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>The settings of a plug-in which answers for an NPC.</summary>
public class NpcTalkPlugInConfiguration
{
    /// <summary>Gets or sets the NPC. Without one it's the usual one of the plug-in, if it has one.</summary>
    public MonsterDefinition? Npc { get; set; }
}
