// <copyright file="DismantleConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Dismantle;

/// <summary>Host configuration for equipment dismantling (off by default, always disabled in Arena).</summary>
public sealed class DismantleConfiguration
{
    /// <summary>Gets or sets a value indicating whether equipment dismantling is enabled (off by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the base Zen awarded per item upgrade level before capping at the merchant sell price.</summary>
    public int BaseZenPerLevel { get; set; } = 1_000;

    /// <summary>Gets or sets the bonus Zen added for ancient or socketed items before capping at the merchant sell price.</summary>
    public int AncientOrSocketBonusZen { get; set; } = 5_000;

    /// <summary>Gets or sets the bonus Zen added for excellent items or items upgraded to +9 and above before capping at the merchant sell price.</summary>
    public int ExcellentOrHighLevelBonusZen { get; set; } = 2_500;
}
