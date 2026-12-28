// <copyright file="ResetVipConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>VIP discounts and bonuses for <see cref="ResetOptionsConfiguration"/>.</summary>
public class ResetVipConfig
{
    /// <summary>Gets or sets a value indicating whether VIP benefits apply to resets.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the minimum VIP level required.</summary>
    public int MinimumVipLevel { get; set; } = 1;

    /// <summary>Gets or sets the level reduction for VIPs.</summary>
    public int LevelReduction { get; set; } = 20;

    /// <summary>Gets or sets the Zen discount percentage (0..100).</summary>
    public int ZenDiscountPercent { get; set; } = 20;

    /// <summary>Gets or sets the coin discount percentage (0..100).</summary>
    public int CoinsDiscountPercent { get; set; } = 20;

    /// <summary>Gets or sets additional daily resets allowed for VIPs.</summary>
    public int ExtraDailyResets { get; set; } = 2;

    /// <summary>Gets or sets bonus percentage applied to granted reset points.</summary>
    public int ExtraPointsPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether VIP reductions apply to Relife as well.</summary>
    public bool AppliesToRelife { get; set; } = true;
}
