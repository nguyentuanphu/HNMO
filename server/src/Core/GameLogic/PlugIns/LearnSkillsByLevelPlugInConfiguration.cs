// <copyright file="LearnSkillsByLevelPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Which skills a character learns with its level.</summary>
public class LearnSkillsByLevelPlugInConfiguration
{
    /// <summary>Gets or sets the skills.</summary>
    [Display(Name = nameof(PlugInResources.LearnSkillsByLevelPlugInConfiguration_Skills_Name), ResourceType = typeof(PlugInResources))]
    public ICollection<SkillOfLevel> Skills { get; set; } = [];

    /// <summary>Creates the default settings: three skills for each of the seven classes.</summary>
    /// <returns>The settings.</returns>
    public static LearnSkillsByLevelPlugInConfiguration CreateDefault() => new()
    {
        Skills = [.. from index in Enumerable.Range(0, 7) from entry in new[] { (0, 80), (1, 150), (2, 220) } select new SkillOfLevel { SkillNumber = (short)(700 + (4 * index) + entry.Item1), MinimumLevel = entry.Item2 }],
    };

    /// <summary>A skill which is learned with a level.</summary>
    public class SkillOfLevel
    {
        /// <summary>Gets or sets the number of the skill.</summary>
        [Display(Name = nameof(PlugInResources.LearnSkillsByLevelPlugInConfiguration_SkillNumber_Name), ResourceType = typeof(PlugInResources))]
        public short SkillNumber { get; set; }

        /// <summary>Gets or sets the level.</summary>
        [Display(Name = nameof(PlugInResources.LearnSkillsByLevelPlugInConfiguration_MinimumLevel_Name), ResourceType = typeof(PlugInResources))]
        public int MinimumLevel { get; set; }
    }
}
