// <copyright file="ZenTableEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The amount of money which monsters of a map drop, instead of an amount derived from the experience.
/// </summary>
/// <param name="Minimum">The lowest amount.</param>
/// <param name="Maximum">The highest amount.</param>
/// <param name="LevelMultiplierChance">The chance to multiply the amount by the level of the monster, out of 10,000.</param>
public sealed record ZenTableEntry(int Minimum, int Maximum, int LevelMultiplierChance = 0);
