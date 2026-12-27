// <copyright file="ResetWebsiteConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Website action permissions and fees for <see cref="ResetOptionsConfiguration"/>.</summary>
public class ResetWebsiteConfig
{
    /// <summary>Gets or sets a value indicating whether website reset is allowed.</summary>
    public bool AllowReset { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether website relife is allowed.</summary>
    public bool AllowRelife { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether website add-stats is allowed.</summary>
    public bool AllowAddStats { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether website clear-stats is allowed.</summary>
    public bool AllowClearStats { get; set; } = true;

    /// <summary>Gets or sets the Zen cost for website clear-stats.</summary>
    public long ClearStatsZen { get; set; } = 1_000_000;

    /// <summary>Gets or sets the coin cost for website clear-stats.</summary>
    public int ClearStatsCoins { get; set; }

    /// <summary>Gets or sets the coin type for website clear-stats.</summary>
    public CashShopCoinType ClearStatsCoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets a value indicating whether website clear-master-skills is allowed.</summary>
    public bool AllowClearMasterSkills { get; set; } = true;

    /// <summary>Gets or sets the Zen cost for website clear-master-skills.</summary>
    public long ClearMasterSkillsZen { get; set; } = 5_000_000;

    /// <summary>Gets or sets the coin cost for website clear-master-skills.</summary>
    public int ClearMasterSkillsCoins { get; set; }

    /// <summary>Gets or sets the coin type for website clear-master-skills.</summary>
    public CashShopCoinType ClearMasterSkillsCoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets a value indicating whether delegated auto-reset toggling from the website is allowed.</summary>
    public bool AllowDelegatedSwitch { get; set; } = true;
}
