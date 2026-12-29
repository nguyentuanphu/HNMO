// <copyright file="ExtensionJewelConsumeHandlerPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// The configuration for the <see cref="ExtensionJewelConsumeHandlerPlugIn"/>.
/// </summary>
public class ExtensionJewelConsumeHandlerPlugInConfiguration
{
    /// <summary>
    /// Gets or sets the durability which one jewel gives back, at most up to the full durability of the item.
    /// </summary>
    [Range(1, byte.MaxValue)]
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.ExtensionJewelConsumeHandlerPlugInConfiguration_RestoredDurability_Name), Description = nameof(PlugInResources.ExtensionJewelConsumeHandlerPlugInConfiguration_RestoredDurability_Description))]
    public int RestoredDurability { get; set; } = byte.MaxValue;
}
