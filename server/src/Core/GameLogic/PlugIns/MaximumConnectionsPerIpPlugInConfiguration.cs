// <copyright file="MaximumConnectionsPerIpPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings for connections from the same address.</summary>
public class MaximumConnectionsPerIpPlugInConfiguration
{
    /// <summary>Gets or sets how many connections an address may have.</summary>
    [Display(Name = nameof(PlugInResources.MaximumConnectionsPerIpPlugInConfiguration_MaximumConnectionsPerIp_Caption), ResourceType = typeof(PlugInResources))]
    public int MaximumConnectionsPerIp { get; set; } = 3;
}
