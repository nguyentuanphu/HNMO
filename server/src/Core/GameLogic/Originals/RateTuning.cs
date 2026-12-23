// <copyright file="RateTuning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Changes no chances. It stands here until the original part of HNMO takes its place.</summary>
public sealed class RateTuning : IRateTuning
{
    /// <summary>Gets the instance.</summary>
    public static RateTuning Instance { get; } = new();

    /// <inheritdoc />
    public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus) => (defaultSuccess, defaultLuckBonus);

    /// <inheritdoc />
    public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance) => (defaultChance, null);
}
