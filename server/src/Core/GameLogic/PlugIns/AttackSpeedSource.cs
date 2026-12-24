// <copyright file="AttackSpeedSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Which speed of a player counts for a skill.</summary>
public enum AttackSpeedSource
{
    /// <summary>The attack speed.</summary>
    [Display(Name = nameof(PlugInResources.AttackSpeedSource_AttackSpeed), ResourceType = typeof(PlugInResources))]
    AttackSpeed,

    /// <summary>The speed of magic.</summary>
    [Display(Name = nameof(PlugInResources.AttackSpeedSource_MagicSpeed), ResourceType = typeof(PlugInResources))]
    MagicSpeed,
}
