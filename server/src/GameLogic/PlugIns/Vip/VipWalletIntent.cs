// <copyright file="VipWalletIntent.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

/// <summary>A recovery intent persisted before an account or wallet is changed.</summary>
/// <param name="AccountId">The persistent owner.</param>
/// <param name="OperationId">The caller's stable retry identifier.</param>
/// <param name="Plan">The server-validated price and expiry.</param>
/// <param name="Membership">The unchanged subscription interval.</param>
/// <param name="ExperiencePercent">The purchased experience bonus.</param>
/// <param name="ZenPercent">The purchased zen bonus.</param>
/// <param name="NameEn">The purchased level's English name.</param>
/// <param name="NameVi">The purchased level's Vietnamese name.</param>
/// <param name="PreviousGrantIds">Only grants owned by the preceding VIP purchase.</param>
/// <param name="DailyCoins">The purchased daily bonus amount.</param>
/// <param name="DailyCoinType">The purchased daily currency.</param>
/// <param name="Administration">Host attribution for a zero-cost administrative grant; null for player purchases.</param>
/// <param name="Realm">Pinned realm identifier (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>); null defaults to the active realm.</param>
public sealed record VipWalletIntent(Guid AccountId, Guid OperationId, VipPurchasePlan Plan, VipMembership Membership, int ExperiencePercent, int ZenPercent, string NameEn, string NameVi, List<Guid> PreviousGrantIds, int DailyCoins = 0, CashShopCoinType DailyCoinType = CashShopCoinType.GoblinPoints, VipAdministrativeGrant? Administration = null, string? Realm = null);
