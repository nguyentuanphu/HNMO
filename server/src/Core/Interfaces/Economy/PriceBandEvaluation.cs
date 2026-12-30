// <copyright file="PriceBandEvaluation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Outcome of evaluating a proposed price against recent transaction history.</summary>
/// <param name="Band">The classified <see cref="PriceBand"/>.</param>
/// <param name="MedianPrice">The computed median price (0 when history is insufficient).</param>
/// <param name="Ratio">Proposed price divided by <paramref name="MedianPrice"/> (0 when history is insufficient).</param>
/// <param name="FeeRate">Fee fraction applied for this band.</param>
/// <param name="FeeAmount">Calculated fee deducted from the proposed price.</param>
/// <param name="NetAmount">Net amount remaining after deducting <paramref name="FeeAmount"/>.</param>
/// <param name="IsAnomalous">Whether the price falls outside the normal band.</param>
public sealed record PriceBandEvaluation(
    PriceBand Band,
    decimal MedianPrice,
    decimal Ratio,
    decimal FeeRate,
    long FeeAmount,
    long NetAmount,
    bool IsAnomalous);
