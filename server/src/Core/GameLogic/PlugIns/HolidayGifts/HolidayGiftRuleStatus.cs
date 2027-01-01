// <copyright file="HolidayGiftRuleStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

/// <summary>Evaluated configuration status for one holiday gift rule, exposing why an invalid rule is disabled.</summary>
/// <param name="GiftKey">The configured catalog key.</param>
/// <param name="ConfiguredEnabled">Whether the host toggled the rule on.</param>
/// <param name="EffectiveEnabled">Whether the rule is actually active after validation.</param>
/// <param name="ClampedDropChancePercent">The drop chance clamped to <c>0..100</c>.</param>
/// <param name="ReasonEn">English explanation when disabled by validation; empty otherwise.</param>
/// <param name="ReasonVi">Vietnamese explanation when disabled by validation; empty otherwise.</param>
public sealed record HolidayGiftRuleStatus(
    string GiftKey,
    bool ConfiguredEnabled,
    bool EffectiveEnabled,
    double ClampedDropChancePercent,
    string ReasonEn,
    string ReasonVi);
