// <copyright file="KilledMonster.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties of a killed monster which its experience depends on.
/// </summary>
/// <param name="Level">The level.</param>
/// <param name="IsSummoned">Whether it's a summoned monster.</param>
/// <param name="MapMultiplier">The experience multiplier of its map.</param>
public sealed record KilledMonster(float Level, bool IsSummoned, double MapMultiplier);
