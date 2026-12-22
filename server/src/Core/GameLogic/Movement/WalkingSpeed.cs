// <copyright file="WalkingSpeed.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The attributes which decide how fast a player walks.
/// </summary>
/// <param name="Normal">The speed on regular terrain.</param>
/// <param name="Underwater">The speed on underwater maps.</param>
/// <param name="Factor">The factor of effects such as ice. Values of 0 and below count as 1.</param>
/// <param name="IsUnderwater">Whether the player is on an underwater map.</param>
public readonly record struct WalkingSpeed(float Normal, float Underwater, float Factor, bool IsUnderwater);
