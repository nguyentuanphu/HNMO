// <copyright file="NpcTalkPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>The settings of a plug-in which answers for an NPC.</summary>
public class NpcTalkPlugInConfiguration
{
    /// <summary>Gets or sets the NPC. Without one it's the usual one of the plug-in, if it has one.</summary>
    [Display(Name = nameof(PlugInResources.NpcTalkPlugInConfiguration_Npc_Name), Description = nameof(PlugInResources.NpcTalkPlugInConfiguration_Npc_Description), ResourceType = typeof(PlugInResources))]
    public MonsterDefinition? Npc { get; set; }
}
