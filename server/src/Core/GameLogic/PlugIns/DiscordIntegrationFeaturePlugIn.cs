// <copyright file="DiscordIntegrationFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets players link their accounts with Discord, and tells their clients what to show there.</summary>
[Guid("26096524-5D7E-4D13-925C-04AAC0340B70")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DiscordIntegrationFeaturePlugIn_Name), Description = nameof(PlugInResources.DiscordIntegrationFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class DiscordIntegrationFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<DiscordIntegrationConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public DiscordIntegrationConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new DiscordIntegrationConfiguration();
}
