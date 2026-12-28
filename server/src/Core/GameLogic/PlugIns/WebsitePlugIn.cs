// <copyright file="WebsitePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Configures the public player website, secret admin path, theme, and optional Google login.</summary>
[Guid("7A3E9C51-2D84-4B6F-9E07-51C8D2A4F6B3")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WebsitePlugIn_Name), Description = nameof(PlugInResources.WebsitePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class WebsitePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<WebsiteConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public WebsiteConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new WebsiteConfiguration
    {
        AdminPath = WebsiteConfiguration.NewRandomAdminPath(),
    };
}
