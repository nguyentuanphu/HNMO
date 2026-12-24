// <copyright file="NpcChatCommandConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>The settings of <see cref="NpcChatCommandPlugIn"/>.</summary>
public class NpcChatCommandConfiguration : RemoteWindowConfiguration
{
    /// <summary>Gets or sets the merchant; without one nothing happens.</summary>
    [Display(Name = nameof(PlugInResources.NpcChatCommandConfiguration_OpenMerchantNpc_Name), Description = nameof(PlugInResources.NpcChatCommandConfiguration_OpenMerchantNpc_Description), ResourceType = typeof(PlugInResources))]
    public MonsterDefinition? OpenMerchantNpc { get; set; }
}
