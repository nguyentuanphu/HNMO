// <copyright file="SkillCooldownCheckResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Result of evaluating a per-skill cooldown check.</summary>
/// <param name="IsAllowed">Whether the skill use is allowed.</param>
/// <param name="RequiredIntervalMs">Computed minimum interval in milliseconds before tolerance.</param>
/// <param name="ElapsedMs">Elapsed monotonic time in milliseconds since the previous accepted use.</param>
/// <param name="RemainingMs">Remaining cooldown in milliseconds when disallowed, otherwise <c>0</c>.</param>
public sealed record SkillCooldownCheckResult(
    bool IsAllowed,
    int RequiredIntervalMs,
    int ElapsedMs,
    int RemainingMs);
