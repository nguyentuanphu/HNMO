// <copyright file="ItemPriceVariables.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The values which a price formula can use.
/// </summary>
/// <param name="Level">The level of the item.</param>
/// <param name="Durability">The current durability in whole points, rounded up, at most 255.</param>
/// <param name="MaxDurability">The durability of this kind of item.</param>
/// <param name="Value">The value of this kind of item.</param>
/// <param name="DropLevel">The drop level, raised by the item level and by excellent options.</param>
/// <param name="OptionLevel">The level of the additional option.</param>
/// <param name="OptionCount">The number of options.</param>
/// <param name="HealthRecoveryOptionLevel">The level of the health recovery option.</param>
/// <param name="AutomaticPrice">The price which the item would have without a formula.</param>
public readonly record struct ItemPriceVariables(
    int Level,
    int Durability,
    int MaxDurability,
    int Value,
    int DropLevel,
    int OptionLevel,
    int OptionCount,
    int HealthRecoveryOptionLevel,
    long AutomaticPrice);
