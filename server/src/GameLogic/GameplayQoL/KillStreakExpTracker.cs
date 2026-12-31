// <copyright file="KillStreakExpTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GameplayQoL;

using System.Collections.Concurrent;
using HNMO.GameLogic.NPC;

/// <summary>
/// Tracks consecutive monster kills per player and grants tiered bonus experience
/// (10+: +5%, 25+: +10%, 50+: +15%, 100+: +25%) within a 30-second kill window.
/// Disabled in Arena mode.
/// </summary>
public sealed class KillStreakExpTracker
{
    /// <summary>Maximum time allowed between consecutive monster kills before the streak resets.</summary>
    public static readonly TimeSpan StreakWindow = TimeSpan.FromSeconds(30);

    private static readonly int[] MilestoneThresholds = [10, 25, 50, 100];

    private readonly ConcurrentDictionary<Guid, StreakState> _states = new();
    private readonly Func<DateTimeOffset> _utcNow;

    /// <summary>Initializes a new instance of the <see cref="KillStreakExpTracker"/> class.</summary>
    public KillStreakExpTracker()
        : this(() => DateTimeOffset.UtcNow)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="KillStreakExpTracker"/> class with a custom clock.</summary>
    /// <param name="utcNow">Clock delegate for testing.</param>
    internal KillStreakExpTracker(Func<DateTimeOffset> utcNow)
    {
        this._utcNow = utcNow;
    }

    /// <summary>Gets the shared server-wide tracker instance.</summary>
    public static KillStreakExpTracker Shared { get; } = new();

    /// <summary>Gets the bonus multiplier for a given streak count (e.g. 0.05 for +5%).</summary>
    /// <param name="streakCount">Current consecutive kill count.</param>
    /// <returns>Bonus multiplier (>= 0).</returns>
    public static double GetBonusRate(int streakCount) => streakCount switch
    {
        >= 100 => 0.25,
        >= 50 => 0.15,
        >= 25 => 0.10,
        >= 10 => 0.05,
        _ => 0.0,
    };

    /// <summary>Records a monster kill for <paramref name="player"/> and returns the adjusted experience.</summary>
    /// <param name="player">The player.</param>
    /// <param name="killedObject">The killed object.</param>
    /// <param name="baseExperience">Base experience before streak bonus.</param>
    /// <returns>Adjusted experience and current streak count.</returns>
    public (int Experience, int StreakCount, double BonusRate, bool HitMilestone) RecordKill(
        Player player,
        IAttackable killedObject,
        int baseExperience)
    {
        if (baseExperience <= 0
            || PlugIns.Arena.ArenaRules.Active
            || killedObject is not Monster { SummonedBy: null }
            || player.SelectedCharacter is not { } ch)
        {
            return (baseExperience, 0, 0.0, false);
        }

        var now = this._utcNow();
        var charId = ch.Id;
        var next = this._states.AddOrUpdate(
            charId,
            _ => new StreakState(1, now),
            (_, prev) => now - prev.LastKillUtc <= StreakWindow
                ? new StreakState(prev.Count + 1, now)
                : new StreakState(1, now));

        var bonusRate = GetBonusRate(next.Count);
        var adjusted = bonusRate > 0.0
            ? (int)Math.Min(int.MaxValue, Math.Max(baseExperience, Math.Round(baseExperience * (1.0 + bonusRate))))
            : baseExperience;
        var hitMilestone = Array.IndexOf(MilestoneThresholds, next.Count) >= 0;
        return (adjusted, next.Count, bonusRate, hitMilestone);
    }

    /// <summary>Records a kill, applies bonus experience, and notifies the player on milestone tiers.</summary>
    /// <param name="player">The player.</param>
    /// <param name="killedObject">The killed object.</param>
    /// <param name="baseExperience">Base experience before streak bonus.</param>
    /// <returns>The final experience to award.</returns>
    public async ValueTask<int> RecordKillAndApplyBonusAsync(Player player, IAttackable killedObject, int baseExperience)
    {
        var (adjusted, streakCount, bonusRate, hitMilestone) = this.RecordKill(player, killedObject, baseExperience);
        if (hitMilestone)
        {
            var pct = (int)Math.Round(bonusRate * 100);
            await player.ShowLocalizedBlueMessageAsync(
                $"Kill Streak {streakCount}! +{pct}% Bonus EXP.",
                $"Chuỗi hạ gục {streakCount}! +{pct}% EXP thưởng.").ConfigureAwait(false);
        }

        return adjusted;
    }

    /// <summary>Gets the current active streak count for <paramref name="characterId"/>.</summary>
    /// <param name="characterId">Character ID.</param>
    /// <returns>Active kill streak count (0 if expired or none).</returns>
    public int GetCurrentStreak(Guid characterId)
    {
        if (!this._states.TryGetValue(characterId, out var state))
        {
            return 0;
        }

        return this._utcNow() - state.LastKillUtc <= StreakWindow ? state.Count : 0;
    }

    /// <summary>Resets the kill streak for <paramref name="player"/> (e.g. on player death).</summary>
    /// <param name="player">The player.</param>
    public void Reset(Player player)
    {
        if (player.SelectedCharacter is { } ch)
        {
            this._states.TryRemove(ch.Id, out _);
        }
    }

    private readonly record struct StreakState(int Count, DateTimeOffset LastKillUtc);
}
