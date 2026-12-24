// <copyright file="MapRulesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of <see cref="MapRulesPlugIn"/>.</summary>
public class MapRulesConfiguration
{
    /// <summary>Gets or sets a value indicating whether the rules count.</summary>
    [Display(Name = nameof(PlugInResources.MapRulesConfiguration_Enabled_Caption), Description = nameof(PlugInResources.MapRulesConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the rules, one for each map. Only the first one of a map counts.</summary>
    [Display(Name = nameof(PlugInResources.MapRulesConfiguration_Rules_Caption), Description = nameof(PlugInResources.MapRulesConfiguration_Rules_Description), ResourceType = typeof(PlugInResources))]
    public IList<MapRule> Rules { get; set; } = [];
}
