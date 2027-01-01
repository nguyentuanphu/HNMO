// <copyright file="EngagementRewardItemConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Item reward entry inside an engagement reward bundle.</summary>
public sealed class EngagementRewardItemConfig
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the item quantity (at least 1).</summary>
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether this item is post-Classic and rejected in Classic mode.</summary>
    public bool PostClassic { get; set; }
}
