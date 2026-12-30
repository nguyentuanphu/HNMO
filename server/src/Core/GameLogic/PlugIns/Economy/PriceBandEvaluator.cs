// <copyright file="PriceBandEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Economy;

using HNMO.Interfaces;

/// <summary>Pure, overflow-safe rolling median price-band evaluator for market guardrail fee policies.</summary>
public sealed class PriceBandEvaluator : IPriceBandEvaluator
{
    /// <inheritdoc />
    public PriceBandEvaluation Evaluate(long proposedPrice, IReadOnlyList<long> recentPrices, PriceBandOptions options)
    {
        ArgumentNullException.ThrowIfNull(recentPrices);
        ArgumentNullException.ThrowIfNull(options);

        var normalRate = ClampRate(options.NormalFeeRate);
        if (proposedPrice <= 0)
        {
            return new PriceBandEvaluation(PriceBand.InsufficientHistory, 0m, 0m, normalRate, 0L, 0L, true);
        }

        var windowSize = Math.Max(0, options.WindowSize);
        var minSamples = Math.Max(1, options.MinimumSamples);
        if (windowSize == 0 || recentPrices.Count == 0)
        {
            return Insufficient(proposedPrice, normalRate);
        }

        // Collect at most the latest WindowSize strictly positive samples.
        var samples = new List<long>(Math.Min(recentPrices.Count, windowSize));
        for (var i = recentPrices.Count - 1; i >= 0 && samples.Count < windowSize; i--)
        {
            var price = recentPrices[i];
            if (price > 0)
            {
                samples.Add(price);
            }
        }

        if (samples.Count < minSamples)
        {
            return Insufficient(proposedPrice, normalRate);
        }

        samples.Sort();
        var count = samples.Count;
        var median = (count & 1) == 1
            ? samples[count / 2]
            : ((decimal)samples[(count / 2) - 1] + samples[count / 2]) / 2m;

        var ratio = proposedPrice / median;
        var percent = ratio * 100m;

        var (band, feeRate, isAnomalous) = percent < options.BelowBandPercent
            ? (PriceBand.BelowBand, ClampRate(options.BelowBandFeeRate), true)
            : percent <= options.ElevatedMaxPercent
                ? (PriceBand.Normal, normalRate, false)
                : percent <= options.SpikeThresholdPercent
                    ? (PriceBand.Elevated, ClampRate(options.ElevatedFeeRate), true)
                    : (PriceBand.Spike, ClampRate(options.SpikeFeeRate), true);

        var feeAmount = ComputeFee(proposedPrice, feeRate);
        return new PriceBandEvaluation(band, median, ratio, feeRate, feeAmount, proposedPrice - feeAmount, isAnomalous);
    }

    private static decimal ClampRate(decimal rate) => Math.Clamp(rate, 0m, 1m);

    private static long ComputeFee(long proposedPrice, decimal feeRate)
    {
        var fee = (long)decimal.Round(proposedPrice * feeRate, 0, MidpointRounding.AwayFromZero);
        return Math.Clamp(fee, 0L, proposedPrice);
    }

    private static PriceBandEvaluation Insufficient(long proposedPrice, decimal normalRate)
    {
        var fee = ComputeFee(proposedPrice, normalRate);
        return new PriceBandEvaluation(PriceBand.InsufficientHistory, 0m, 0m, normalRate, fee, proposedPrice - fee, false);
    }
}
