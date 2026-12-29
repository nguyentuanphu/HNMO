// <copyright file="ClearMasterSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Configuration;

/// <summary>Effective settings for <c>/clearmaster</c>.</summary>
/// <param name="AllowClearMasterSkills">Whether clearing master skills is enabled.</param>
/// <param name="ClearMasterZen">Zen fee required.</param>
/// <param name="ClearMasterCoins">Coin fee required.</param>
/// <param name="ClearMasterCoinType">Currency type for the coin fee.</param>
public sealed record ClearMasterSettings(
    bool AllowClearMasterSkills = true,
    int ClearMasterZen = 5_000_000,
    int ClearMasterCoins = 0,
    CashShopCoinType ClearMasterCoinType = CashShopCoinType.GoblinPoints);
