// <copyright file="ResetPointTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The points for a reset, from some number of resets on.</summary>
public class ResetPointTier
{
    /// <summary>Gets or sets the number of the first reset for which it counts.</summary>
    [Display(Name = nameof(PlugInResources.ResetPointTier_MinimumResetCount_Name), ResourceType = typeof(PlugInResources))]
    public int MinimumResetCount { get; set; }

    /// <summary>Gets or sets the points for each of these resets.</summary>
    [Display(Name = nameof(PlugInResources.ResetPointTier_PointsGranted_Name), ResourceType = typeof(PlugInResources))]
    public int PointsGranted { get; set; }
}
