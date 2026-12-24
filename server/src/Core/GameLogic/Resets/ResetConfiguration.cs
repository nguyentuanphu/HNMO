// <copyright file="ResetConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using HNMO.DataModel.Configuration.Items;

/// <summary>The settings of the resets.</summary>
/// <remarks>Unconfirmed: the names, because the specification has others than the texts of the panel.</remarks>
public class ResetConfiguration
{
    /// <summary>Gets or sets the highest number of resets; 0 for no limit.</summary>
    public int ResetLimit { get; set; }

    /// <summary>Gets or sets the level which is needed.</summary>
    public int RequiredLevel { get; set; } = 400;

    /// <summary>Gets or sets the level after the reset.</summary>
    public int LevelAfterReset { get; set; } = 1;

    /// <summary>Gets or sets the price.</summary>
    public int RequiredMoney { get; set; } = 10_000_000;

    /// <summary>Gets or sets a value indicating whether the price is multiplied by the number of the reset.</summary>
    public bool MultiplyRequiredMoneyByResetCount { get; set; } = true;

    /// <summary>Gets or sets the item which is needed, if there is one.</summary>
    public ItemDefinition? RequiredResetItem { get; set; }

    /// <summary>Gets or sets how many of these items are needed. Without anything it's one for each reset.</summary>
    public IList<ResetItemCostTier> ItemCostTiers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the stats begin again as well.</summary>
    public bool ResetStats { get; set; } = true;

    /// <summary>Gets or sets the points for a reset; 0 for the value of the character.</summary>
    public int PointsPerReset { get; set; } = 500;

    /// <summary>Gets or sets the points by the number of the reset. They replace <see cref="PointsPerReset"/>.</summary>
    public IList<ResetPointTier> PointsTiers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the points are multiplied by the number of the reset.</summary>
    public bool MultiplyPointsByResetCount { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the points of all resets up to this one are given.</summary>
    public bool CumulativeResetPoints { get; set; }

    /// <summary>Gets or sets a value indicating whether the points replace the free ones, instead of being added.</summary>
    public bool ReplacePointsPerReset { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the character goes home.</summary>
    public bool MoveHome { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the player goes back to its characters.</summary>
    public bool LogOut { get; set; }
}
