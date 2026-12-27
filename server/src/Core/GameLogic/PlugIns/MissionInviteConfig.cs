// <copyright file="MissionInviteConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for player referral/invite rewards.</summary>
public class MissionInviteConfig
{
    /// <summary>Gets or sets a value indicating whether the invite program is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the reward currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the level required by the invited account before rewards trigger.</summary>
    public int RequiredLevel { get; set; } = 150;

    /// <summary>Gets or sets coins granted to the inviter.</summary>
    public int InviterCoins { get; set; } = 100;

    /// <summary>Gets or sets coins granted to the invited account.</summary>
    public int InvitedCoins { get; set; } = 30;

    /// <summary>Gets or sets a value indicating whether referrals sharing the same IP address are refused.</summary>
    public bool RefuseSameAddress { get; set; } = true;
}
