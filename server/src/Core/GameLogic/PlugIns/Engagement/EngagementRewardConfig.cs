// <copyright file="EngagementRewardConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using HNMO.DataModel.Configuration;

/// <summary>Bound, no-expiry gift-box reward bundle for free pass milestones and weekly rankings.</summary>
public sealed class EngagementRewardConfig
{
    /// <summary>Gets or sets the Zen amount (non-negative).</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the coin amount (non-negative).</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the item rewards.</summary>
    public List<EngagementRewardItemConfig> Items { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the reward requires post-Classic features.</summary>
    public bool PostClassic { get; set; }

    /// <summary>Gets or sets an optional skill identifier associated with the reward.</summary>
    public int? RequiredSkillId { get; set; }

    /// <summary>Gets or sets a value indicating whether the skill referenced by <see cref="RequiredSkillId"/> is post-Classic.</summary>
    public bool RequiredSkillIsPostClassic { get; set; }

    /// <summary>Gets a value indicating whether at least one positive reward component is present.</summary>
    public bool HasReward => this.Zen > 0 || this.Coins > 0 || this.Items.Any(i => i is not null && i.Count > 0);
}
