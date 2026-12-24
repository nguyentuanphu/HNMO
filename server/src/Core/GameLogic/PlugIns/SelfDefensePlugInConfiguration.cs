// <copyright file="SelfDefensePlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of the self-defense.</summary>
public class SelfDefensePlugInConfiguration
{
    /// <summary>Gets or sets how long a player may defend after the attack.</summary>
    [Display(Name = nameof(PlugInResources.SelfDefensePlugInConfiguration_SelfDefenseTimeOut_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan SelfDefenseTimeOut { get; set; } = TimeSpan.FromMinutes(1);
}
