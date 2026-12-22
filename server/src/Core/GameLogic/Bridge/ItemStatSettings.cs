// <copyright file="ItemStatSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

/// <summary>
/// The settings of a kind of item.
/// </summary>
/// <param name="Requirements">The settings for its requirements.</param>
/// <param name="Bonuses">The formulas for its excellent and ancient bonuses.</param>
public sealed record ItemStatSettings(ItemRequirementProfile Requirements, BonusProfile Bonuses);
