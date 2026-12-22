// <copyright file="ScrollEffects.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The effects of Season 9 scrolls which change a hit.
/// </summary>
/// <param name="AbsorbsHealthDamage">Whether the spell of protection is active.</param>
/// <param name="ShieldBurnPercent">The percentage of the shield burn, or <c>null</c> without it.</param>
public readonly record struct ScrollEffects(bool AbsorbsHealthDamage, int? ShieldBurnPercent);
