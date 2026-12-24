// <copyright file="RemoteWindowConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings of a command which opens the window of an NPC from afar.</summary>
public abstract class RemoteWindowConfiguration
{
    /// <summary>Gets or sets the VIP level which is needed; 0 for everybody.</summary>
    [Display(Name = nameof(PlugInResources.NpcChatCommandConfiguration_MinimumVipLevel_Name), Description = nameof(PlugInResources.NpcChatCommandConfiguration_MinimumVipLevel_Description), ResourceType = typeof(PlugInResources))]
    public int MinimumVipLevel { get; set; }

    /// <summary>Gets or sets what a player is told whose VIP level is too low.</summary>
    [Display(Name = nameof(PlugInResources.NpcChatCommandConfiguration_InsufficientVipLevelMessage_Name), Description = nameof(PlugInResources.NpcChatCommandConfiguration_InsufficientVipLevelMessage_Description), ResourceType = typeof(PlugInResources))]
    public LocalizedString InsufficientVipLevelMessage { get; set; } = "Insufficient VIP level to use this command||vi=Cấp VIP không đủ để dùng lệnh này";
}
