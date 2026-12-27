// <copyright file="HnmoStateRetentionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="HnmoStateRetentionPlugIn"/>.</summary>
public class HnmoStateRetentionConfiguration
{
    /// <summary>Gets or sets the state file path inside the <c>save/</c> directory.</summary>
    [Required]
    [Display(Name = nameof(PlugInResources.HnmoStateRetentionConfiguration_FileName_Caption), Description = nameof(PlugInResources.HnmoStateRetentionConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    /// <summary>Gets or sets how many days finished state records are retained before archival.</summary>
    [Range(1, 3650)]
    [Display(Name = nameof(PlugInResources.HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Caption), Description = nameof(PlugInResources.HnmoStateRetentionConfiguration_ArchiveFinishedDataAfterDays_Description), ResourceType = typeof(PlugInResources))]
    public int ArchiveFinishedDataAfterDays { get; set; } = 30;
}
