// <copyright file="RegenerationConditions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The attributes of a player which decide whether and how fast the player regenerates.
/// </summary>
/// <param name="Resting">Above 0 while the player rests.</param>
/// <param name="ShieldRecoveryActive">At least 1 where the shield recovers.</param>
/// <param name="ShieldRecoveryHiatus">The seconds without a disturbance of the shield recovery.</param>
public readonly record struct RegenerationConditions(float Resting = 0, float ShieldRecoveryActive = 0, float ShieldRecoveryHiatus = 0);
