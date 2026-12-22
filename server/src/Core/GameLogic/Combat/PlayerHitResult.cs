// <copyright file="PlayerHitResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// What a hit changes on a player.
/// </summary>
/// <param name="HealthLoss">The health which the player loses, including what the shield couldn't absorb.</param>
/// <param name="Shield">The remaining shield.</param>
/// <param name="Mana">The remaining mana.</param>
/// <param name="ShowsShieldBurst">Whether the burst of the shield is shown.</param>
public readonly record struct PlayerHitResult(uint HealthLoss, float Shield, float Mana, bool ShowsShieldBurst);
