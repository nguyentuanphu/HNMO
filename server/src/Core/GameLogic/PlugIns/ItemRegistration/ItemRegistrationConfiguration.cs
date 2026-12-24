// <copyright file="ItemRegistrationConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemRegistration;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings for registering items.</summary>
public class ItemRegistrationConfiguration
{
    /// <summary>Gets or sets the rules of the NPCs.</summary>
    [Display(Name = nameof(PlugInResources.ItemRegistrationConfiguration_Rules_Name), Description = nameof(PlugInResources.ItemRegistrationConfiguration_Rules_Description), ResourceType = typeof(PlugInResources))]
    public IList<NpcItemRegistrationRule> Rules { get; set; } = [];
}
