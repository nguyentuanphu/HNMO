// <copyright file="PKClearConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of <see cref="PkClearChatCommandPlugIn"/>.</summary>
public class PKClearConfiguration
{
    /// <summary>Gets or sets a value indicating whether players can clear their own murders. Otherwise only game masters can do it.</summary>
    [Display(Name = nameof(PlugInResources.PKClearConfiguration_AllowRegularPlayers_Name), Description = nameof(PlugInResources.PKClearConfiguration_AllowRegularPlayers_Description), ResourceType = typeof(PlugInResources))]
    public bool AllowRegularPlayers { get; set; } = true;

    /// <summary>Gets or sets the price for each murder.</summary>
    [Display(Name = nameof(PlugInResources.PKClearConfiguration_ZenCostPerKill_Name), Description = nameof(PlugInResources.PKClearConfiguration_ZenCostPerKill_Description), ResourceType = typeof(PlugInResources))]
    public int ZenCostPerKill { get; set; } = 1_000_000;
}
