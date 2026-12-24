// <copyright file="HappyHourRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What everybody gets more during a happy hour.</summary>
/// <param name="Experience">The multiplier of experience.</param>
/// <param name="Items">The multiplier of dropped items.</param>
/// <param name="ExcellentBonus">The number which is added to the chance of the general excellent groups.</param>
public sealed record HappyHourRates(float Experience, double Items, double ExcellentBonus)
{
    /// <summary>Gets the rates which change nothing.</summary>
    public static HappyHourRates None { get; } = new(1, 1, 0);
}
