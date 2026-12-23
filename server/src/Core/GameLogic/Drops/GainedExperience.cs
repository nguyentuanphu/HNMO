// <copyright file="GainedExperience.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What one player got for a kill.</summary>
/// <param name="Player">The player.</param>
/// <param name="Experience">The calculated experience, even if the player couldn't take all of it.</param>
public readonly record struct GainedExperience(Player Player, long Experience);
