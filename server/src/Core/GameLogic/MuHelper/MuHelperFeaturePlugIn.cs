// <copyright file="MuHelperFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets players use the helper of the client, for Zen.</summary>
/// <remarks>The data of Classic switches it off by its settings, and sets the highest level to 350 there.</remarks>
[Guid("E90A72C3-0459-4323-B6D3-171F88D35542")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperFeaturePlugIn_Name), Description = nameof(PlugInResources.MuHelperFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MuHelperFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<MuHelperConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public MuHelperConfiguration? Configuration { get; set; } = CreateDefault();

    /// <inheritdoc />
    public object CreateDefaultConfig() => CreateDefault();

    private static MuHelperConfiguration CreateDefault() => new()
    {
        CostPerStage = [20, 50, 80, 100, 120],
        PayInterval = TimeSpan.FromMinutes(5),
        StageInterval = TimeSpan.FromMinutes(200),
        Enabled = true,
        MinLevel = 80,
        VipMinLevel = 1,
        MaxLevel = 400,
    };
}
