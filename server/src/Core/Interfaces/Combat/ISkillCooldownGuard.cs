// <copyright file="ISkillCooldownGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Provides monotonic tick-based per-skill cooldown evaluation with attack-speed scaling and bounded state.</summary>
public interface ISkillCooldownGuard
{
    /// <summary>Gets the default policy used for season gating and defaults.</summary>
    SkillCooldownPolicy DefaultPolicy { get; }

    /// <summary>Returns whether this guard is enabled for the specified realm season key.</summary>
    /// <param name="season">The realm season key (for example <c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <returns><c>true</c> when enabled and supported for <paramref name="season"/>.</returns>
    bool IsEnabledForSeason(string season);

    /// <summary>Computes the required cooldown interval in milliseconds for the given attack speed and policy.</summary>
    /// <param name="attackSpeed">Effective character attack speed.</param>
    /// <param name="policy">Policy parameters controlling scaling and minimum floor.</param>
    /// <returns>Required interval in milliseconds clamped to the minimum animation floor.</returns>
    int ComputeRequiredIntervalMs(int attackSpeed, SkillCooldownPolicy policy);

    /// <summary>Evaluates whether <paramref name="playerId"/> may use <paramref name="skillNumber"/> and records the tick when allowed.</summary>
    /// <param name="playerId">The player or character identifier.</param>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="attackSpeed">Effective character attack speed.</param>
    /// <param name="policy">Policy parameters to apply.</param>
    /// <returns>The cooldown check outcome.</returns>
    SkillCooldownCheckResult EvaluateAndRecord(Guid playerId, short skillNumber, int attackSpeed, SkillCooldownPolicy policy);

    /// <summary>Evaluates whether <paramref name="playerId"/> may use <paramref name="skillNumber"/> and records the tick only when <paramref name="isLearned"/> is <c>true</c>.</summary>
    /// <param name="playerId">The player or character identifier.</param>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="attackSpeed">Effective character attack speed.</param>
    /// <param name="policy">Policy parameters to apply.</param>
    /// <param name="isLearned">Whether the character has actually learned the skill.</param>
    /// <returns>The cooldown check outcome; unlearned skills are denied without modifying tracked state.</returns>
    SkillCooldownCheckResult EvaluateAndRecord(Guid playerId, short skillNumber, int attackSpeed, SkillCooldownPolicy policy, bool isLearned)
        => isLearned
            ? this.EvaluateAndRecord(playerId, skillNumber, attackSpeed, policy)
            : new SkillCooldownCheckResult(false, this.ComputeRequiredIntervalMs(attackSpeed, policy), 0, 0);

    /// <summary>Removes all tracked skill timestamps for <paramref name="playerId"/>.</summary>
    /// <param name="playerId">The player identifier.</param>
    void RemovePlayer(Guid playerId);

    /// <summary>Removes tracked player entries idle for at least <paramref name="maxIdle"/>.</summary>
    /// <param name="maxIdle">Maximum idle duration to retain.</param>
    /// <returns>The number of player records removed.</returns>
    int CleanupStaleEntries(TimeSpan maxIdle);
}
