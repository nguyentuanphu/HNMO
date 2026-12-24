// <copyright file="ResetItemCostTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>How many items a reset costs, from some number of resets on.</summary>
public class ResetItemCostTier
{
    /// <summary>Gets or sets the number of the first reset for which it counts.</summary>
    [Display(Name = nameof(PlugInResources.ResetItemCostTier_MinimumResetCount_Name), ResourceType = typeof(PlugInResources))]
    public int MinimumResetCount { get; set; }

    /// <summary>Gets or sets how many of the items are needed.</summary>
    [Display(Name = nameof(PlugInResources.ResetItemCostTier_RequiredItemAmount_Name), ResourceType = typeof(PlugInResources))]
    public int RequiredItemAmount { get; set; }
}
