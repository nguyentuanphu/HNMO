// <copyright file="GensFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Properties;

/// <summary>Switches the gens on, and has their settings.</summary>
[Guid("3C2B9D57-6E1A-4F84-9B0D-7A5E2C8F1D46")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GensFeaturePlugIn_Name), Description = nameof(PlugInResources.GensFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GensFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<GensConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public GensConfiguration? Configuration { get; set; }

    /// <summary>Gets the settings, or the usual ones if there are none.</summary>
    internal GensConfiguration Settings => this.Configuration ??= GensConfiguration.CreateDefault();

    /// <inheritdoc />
    public object CreateDefaultConfig() => GensConfiguration.CreateDefault();
}
