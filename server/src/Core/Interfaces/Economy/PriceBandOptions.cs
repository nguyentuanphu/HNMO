// <copyright file="PriceBandOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Configures rolling median price-band thresholds, fee rates, and opt-in activation.</summary>
/// <remarks>
/// With defaults (<see cref="BelowBandPercent"/> = 85, <see cref="BelowBandFeeRate"/> = 0.05, <see cref="NormalFeeRate"/> = 0.02),
/// prices in 85%..125% (including 85%..99%) remain in <see cref="PriceBand.Normal"/> with the 2% fee, while prices below 85% trigger the 5% <see cref="PriceBand.BelowBand"/> fee.
/// </remarks>
/// <param name="Enabled">Whether price-band guardrails are enabled (defaults to <c>false</c>).</param>
/// <param name="MinimumSamples">Minimum positive price samples required before classifying bands.</param>
/// <param name="WindowSize">Maximum number of most recent positive price samples considered.</param>
/// <param name="BelowBandPercent">Exclusive upper percentage for <see cref="PriceBand.BelowBand"/> (defaults to 85).</param>
/// <param name="ElevatedMaxPercent">Inclusive upper percentage for <see cref="PriceBand.Normal"/> (defaults to 125).</param>
/// <param name="SpikeThresholdPercent">Inclusive upper percentage for <see cref="PriceBand.Elevated"/> (defaults to 200).</param>
/// <param name="BelowBandFeeRate">Fee fraction applied to <see cref="PriceBand.BelowBand"/> trades.</param>
/// <param name="NormalFeeRate">Fee fraction applied to <see cref="PriceBand.Normal"/> and insufficient-history trades.</param>
/// <param name="ElevatedFeeRate">Fee fraction applied to <see cref="PriceBand.Elevated"/> trades.</param>
/// <param name="SpikeFeeRate">Fee fraction applied to <see cref="PriceBand.Spike"/> trades.</param>
public sealed record PriceBandOptions(
    bool Enabled = false,
    int MinimumSamples = 5,
    int WindowSize = 50,
    decimal BelowBandPercent = 85m,
    decimal ElevatedMaxPercent = 125m,
    decimal SpikeThresholdPercent = 200m,
    decimal BelowBandFeeRate = 0.05m,
    decimal NormalFeeRate = 0.02m,
    decimal ElevatedFeeRate = 0.08m,
    decimal SpikeFeeRate = 0.15m)
{
    /// <summary>Returns whether price-band guardrails are enabled for the specified realm season key.</summary>
    /// <param name="season">The realm season key (for example <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns><c>false</c> when disabled or when <paramref name="season"/> is <c>classic</c>.</returns>
    public bool IsEnabledForSeason(string season)
        => this.Enabled && !string.Equals(HnmoSeasonInstance.Normalize(season), "classic", StringComparison.OrdinalIgnoreCase);
}
