// <copyright file="GameServerRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Immutable snapshot of runtime server rate multipliers and additive item drop bonus.</summary>
/// <param name="ExperienceRate">Multiplier for normal monster experience (defaults to 1.0).</param>
/// <param name="MasterExperienceRate">Multiplier for master monster experience (defaults to 1.0).</param>
/// <param name="ItemDropRate">Multiplier for monster item drops (defaults to 1.0).</param>
/// <param name="ZenDropRate">Multiplier for monster Zen drops (defaults to 1.0).</param>
/// <param name="BonusItemDropRate">Additive bonus added to the effective item drop rate (defaults to 0.0).</param>
public sealed record GameServerRates(
    double ExperienceRate = 1.0,
    double MasterExperienceRate = 1.0,
    double ItemDropRate = 1.0,
    double ZenDropRate = 1.0,
    double BonusItemDropRate = 0.0)
{
    /// <summary>Gets the neutral default rates.</summary>
    public static GameServerRates Default { get; } = new();
}
