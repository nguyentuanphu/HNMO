// <copyright file="IPriceBandEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Evaluates proposed market prices against a rolling median price window and band-based fee policy.</summary>
public interface IPriceBandEvaluator
{
    /// <summary>Classifies <paramref name="proposedPrice"/> against <paramref name="recentPrices"/> using <paramref name="options"/>.</summary>
    /// <param name="proposedPrice">The proposed transaction price.</param>
    /// <param name="recentPrices">Recent transaction prices in chronological order.</param>
    /// <param name="options">Threshold and fee configuration.</param>
    /// <returns>The <see cref="PriceBandEvaluation"/> outcome.</returns>
    PriceBandEvaluation Evaluate(long proposedPrice, IReadOnlyList<long> recentPrices, PriceBandOptions options);
}
