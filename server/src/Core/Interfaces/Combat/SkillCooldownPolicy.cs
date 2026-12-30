// <copyright file="SkillCooldownPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Defines tick-based cooldown timing, attack-speed scaling, animation floor, and bounds for a skill check.</summary>
/// <param name="BaseCooldownMs">Baseline interval between uses in milliseconds.</param>
/// <param name="AgilitySpeedFactor">Attack-speed scaling coefficient reducing interval as speed rises.</param>
/// <param name="MinimumAnimationFloorMs">Hard lower bound in milliseconds regardless of attack speed.</param>
/// <param name="ToleranceMs">Allowed timing tolerance in milliseconds for network jitter.</param>
/// <param name="MaximumTrackedSkillsPerPlayer">Maximum skill timestamps retained per player.</param>
/// <param name="StaleEntryMinutes">Idle duration in minutes after which player tracking state can be pruned.</param>
/// <param name="Enabled">Whether cooldown checking is enabled (defaults to <c>false</c> for safe opt-in).</param>
public sealed record SkillCooldownPolicy(
    int BaseCooldownMs = 500,
    double AgilitySpeedFactor = 0.004,
    int MinimumAnimationFloorMs = 150,
    int ToleranceMs = 25,
    int MaximumTrackedSkillsPerPlayer = 32,
    int StaleEntryMinutes = 10,
    bool Enabled = false);
