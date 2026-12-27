// <copyright file="OfflineTradeDecision.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.OfflineTrade;

/// <summary>Result of evaluating whether a player can start an <c>/offtrade</c> session.</summary>
/// <param name="Allowed">Whether starting is permitted.</param>
/// <param name="Reason">The first denial reason encountered, or <see cref="OfflineTradeDenialReason.None"/>.</param>
/// <param name="FeeZen">Required Zen fee (populated on <see cref="OfflineTradeDenialReason.None"/> and <see cref="OfflineTradeDenialReason.NotEnoughZen"/>).</param>
/// <param name="MaxDurationHours">Effective maximum duration in hours (<c>0</c> = unlimited).</param>
/// <param name="StopWhenSoldOut">Whether the session should end once all store items are sold.</param>
public readonly record struct OfflineTradeDecision(
    bool Allowed,
    OfflineTradeDenialReason Reason,
    int FeeZen,
    int MaxDurationHours,
    bool StopWhenSoldOut);
