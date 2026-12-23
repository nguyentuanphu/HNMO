// <copyright file="MuHelperConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>The settings for the helper of the client.</summary>
public class MuHelperConfiguration
{
    /// <summary>Gets or sets the price for each level of the character, for one stage after the other. The last one stays.</summary>
    public IList<int> CostPerStage { get; set; } = [];

    /// <summary>Gets or sets the time after which it costs again.</summary>
    public TimeSpan PayInterval { get; set; }

    /// <summary>Gets or sets the length of a stage.</summary>
    public TimeSpan StageInterval { get; set; }

    /// <summary>Gets or sets a value indicating whether players can use it.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the lowest level.</summary>
    public int MinLevel { get; set; }

    /// <summary>Gets or sets the lowest level for a VIP. It only counts if it's below the usual one.</summary>
    public int VipMinLevel { get; set; }

    /// <summary>Gets or sets the highest level. Master levels don't count.</summary>
    public int MaxLevel { get; set; }

    /// <summary>Gets the lowest level for a player.</summary>
    /// <param name="isVip">Whether the player is a VIP.</param>
    /// <returns>The level.</returns>
    public int GetMinimumLevel(bool isVip) => isVip ? Math.Min(this.VipMinLevel, this.MinLevel) : this.MinLevel;
}
