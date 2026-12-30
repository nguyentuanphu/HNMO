// <copyright file="SkillCooldownGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Interfaces;

/// <summary>Default monotonic tick-based per-skill cooldown guard with attack-speed scaling and bounded per-player state.</summary>
/// <param name="defaultPolicy">Optional default policy (defaults to opt-in disabled, 500 ms base, 150 ms floor).</param>
/// <param name="timeProvider">Optional monotonic time provider (defaults to <see cref="TimeProvider.System"/>).</param>
public sealed class SkillCooldownGuard(SkillCooldownPolicy? defaultPolicy = null, TimeProvider? timeProvider = null) : ISkillCooldownGuard
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<Guid, PlayerSkillState> _players = new();

    /// <inheritdoc />
    public SkillCooldownPolicy DefaultPolicy { get; } = defaultPolicy ?? new SkillCooldownPolicy();

    /// <summary>Returns whether the specified realm supports per-skill cooldown checks (Classic is off).</summary>
    /// <param name="season">The realm season key.</param>
    /// <returns><c>false</c> for Classic; <c>true</c> for non-classic realms.</returns>
    public static bool IsSeasonSupported(string? season)
        => !string.Equals(HnmoSeasonInstance.Normalize(season), "classic", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public bool IsEnabledForSeason(string season)
        => this.DefaultPolicy.Enabled && IsSeasonSupported(season);

    /// <inheritdoc />
    public int ComputeRequiredIntervalMs(int attackSpeed, SkillCooldownPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var floorMs = Math.Max(0, policy.MinimumAnimationFloorMs);
        var baseMs = Math.Max(floorMs, policy.BaseCooldownMs);
        var speed = Math.Max(0, attackSpeed);
        var factor = Math.Max(0.0, policy.AgilitySpeedFactor);
        var scaled = baseMs / (1.0 + (speed * factor));
        var rounded = (int)Math.Round(scaled);
        return Math.Clamp(rounded, floorMs, baseMs);
    }

    /// <inheritdoc />
    public SkillCooldownCheckResult EvaluateAndRecord(Guid playerId, short skillNumber, int attackSpeed, SkillCooldownPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var requiredMs = this.ComputeRequiredIntervalMs(attackSpeed, policy);
        if (playerId == Guid.Empty)
        {
            return new SkillCooldownCheckResult(true, requiredMs, 0, 0);
        }

        var nowTicks = this._timeProvider.GetTimestamp();
        var state = this._players.GetOrAdd(playerId, static _ => new PlayerSkillState());
        var maxSkills = Math.Max(1, policy.MaximumTrackedSkillsPerPlayer);

        lock (state.SyncRoot)
        {
            state.LastSeenTicks = nowTicks;
            if (!state.LastSkillTicks.TryGetValue(skillNumber, out var previousTicks))
            {
                if (state.LastSkillTicks.Count >= maxSkills)
                {
                    var oldestKey = state.LastSkillTicks.MinBy(kv => kv.Value).Key;
                    state.LastSkillTicks.Remove(oldestKey);
                }

                state.LastSkillTicks[skillNumber] = nowTicks;
                return new SkillCooldownCheckResult(true, requiredMs, 0, 0);
            }

            var elapsed = this._timeProvider.GetElapsedTime(previousTicks, nowTicks);
            var elapsedMs = (int)Math.Clamp(elapsed.TotalMilliseconds, 0.0, int.MaxValue);
            var effectiveRequiredMs = Math.Max(0, requiredMs - Math.Max(0, policy.ToleranceMs));
            if (elapsedMs < effectiveRequiredMs)
            {
                return new SkillCooldownCheckResult(false, requiredMs, elapsedMs, effectiveRequiredMs - elapsedMs);
            }

            state.LastSkillTicks[skillNumber] = nowTicks;
            return new SkillCooldownCheckResult(true, requiredMs, elapsedMs, 0);
        }
    }

    /// <inheritdoc />
    public SkillCooldownCheckResult EvaluateAndRecord(Guid playerId, short skillNumber, int attackSpeed, SkillCooldownPolicy policy, bool isLearned)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (!isLearned)
        {
            return new SkillCooldownCheckResult(false, this.ComputeRequiredIntervalMs(attackSpeed, policy), 0, 0);
        }

        return this.EvaluateAndRecord(playerId, skillNumber, attackSpeed, policy);
    }

    /// <inheritdoc />
    public void RemovePlayer(Guid playerId) => this._players.TryRemove(playerId, out _);

    /// <inheritdoc />
    public int CleanupStaleEntries(TimeSpan maxIdle)
    {
        var threshold = maxIdle < TimeSpan.Zero ? TimeSpan.Zero : maxIdle;
        var nowTicks = this._timeProvider.GetTimestamp();
        var removed = 0;

        foreach (var (playerId, state) in this._players)
        {
            bool isStale;
            lock (state.SyncRoot)
            {
                isStale = this._timeProvider.GetElapsedTime(state.LastSeenTicks, nowTicks) >= threshold;
            }

            if (isStale && this._players.TryRemove(playerId, out _))
            {
                removed++;
            }
        }

        return removed;
    }

    private sealed class PlayerSkillState
    {
        public Lock SyncRoot { get; } = new();

        public long LastSeenTicks { get; set; }

        public Dictionary<short, long> LastSkillTicks { get; } = [];
    }
}
