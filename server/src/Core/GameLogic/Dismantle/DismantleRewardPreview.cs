// <copyright file="DismantleRewardPreview.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Dismantle;

/// <summary>Exact Zen and jewel yield previewed before confirming a dismantle within 15 seconds.</summary>
/// <param name="Zen">Exact Zen yield (capped at regular merchant selling price).</param>
/// <param name="Jewels">Expected jewel rewards (empty if suppressed for merchant/bot-sold items).</param>
/// <param name="JewelsSuppressed">True when jewels were suppressed due to regular merchant supply or bot-sold origin.</param>
/// <param name="ExpiresAtUtc">UTC timestamp when this confirmation expires.</param>
public sealed record DismantleRewardPreview(
    int Zen,
    IReadOnlyList<DismantleJewelReward> Jewels,
    bool JewelsSuppressed,
    DateTime ExpiresAtUtc);
