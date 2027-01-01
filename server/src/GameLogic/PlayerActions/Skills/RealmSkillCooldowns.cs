// <copyright file="RealmSkillCooldowns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Holds active skill cooldowns in memory per Realm (<see cref="IGameContext"/>) and character.
/// Cooldowns are never persisted to the database, survive relog/disconnect/logout/device switches within the same Realm,
/// never leak across characters, accounts, or Realms, and guard concurrent cast requests atomically.
/// </summary>
public static class RealmSkillCooldowns
{
    private static readonly ConditionalWeakTable<IGameContext, RealmBucket> Realms = new();

    /// <summary>
    /// Represents a single active skill cooldown snapshot for client synchronization.
    /// </summary>
    /// <param name="SkillNumber">The canonical skill number.</param>
    /// <param name="RemainingMs">The remaining cooldown in milliseconds.</param>
    /// <param name="TotalMs">The total cooldown length in milliseconds.</param>
    public readonly record struct ActiveCooldownEntry(short SkillNumber, int RemainingMs, int TotalMs);

    /// <summary>
    /// Gets the last-use dictionary for a character in its Realm.
    /// </summary>
    internal static ConcurrentDictionary<short, DateTime> GetLastUsesDictionary(IGameContext gameContext, Character? character)
        => GetBucket(gameContext, character).LastUses;

    /// <summary>
    /// Atomically checks whether a skill consumption request is allowed and deducts requirements / stamps the delay.
    /// Guarantees two concurrent requests on the same character in the same Realm cannot both pass, and a rejected
    /// cast never consumes attributes or starts a cooldown.
    /// </summary>
    internal static bool TryReserveAndConsumeDelay(
        Player player,
        SkillEntry skillEntry,
        Func<bool> checkRequirements,
        Func<bool> hasConsumeRequirements,
        Action consumeRequirements,
        DateTime now)
    {
        if (skillEntry.Skill is not { } skill || player.SelectedCharacter is not { } character)
        {
            return false;
        }

        var bucket = GetBucket(player.GameContext, character);
        lock (bucket.Gate)
        {
            if (!checkRequirements() || !hasConsumeRequirements())
            {
                return false;
            }

            var groupMembers = SkillDelays.GetCooldownGroupMembers(skill.Number);
            DateTime? latestGroupUse = null;
            for (var i = 0; i < groupMembers.Count; i++)
            {
                if (bucket.LastUses.TryGetValue(groupMembers[i], out var memberUse)
                    && (latestGroupUse is null || memberUse > latestGroupUse.Value))
                {
                    latestGroupUse = memberUse;
                }
            }

            var agility = (int)(player.Attributes?[Stats.TotalAgility] ?? 0);
            if (!SkillDelays.HasPassedForAgility(skill.Number, latestGroupUse, now, agility, ClassicRules.Active))
            {
                return false;
            }

            consumeRequirements();
            if (SkillDelays.GetDelay(skill.Number) > TimeSpan.Zero)
            {
                bucket.LastUses[skill.Number] = now;
            }

            return true;
        }
    }

    /// <summary>
    /// Checks whether a skill's delay still runs, so that a cast would be refused.
    /// </summary>
    internal static bool IsCoolingDown(Player player, short skillNumber, DateTime now)
    {
        if (SkillDelays.GetDelay(skillNumber) <= TimeSpan.Zero || player.SelectedCharacter is not { } character)
        {
            return false;
        }

        var bucket = GetBucket(player.GameContext, character);
        var agility = (int)(player.Attributes?[Stats.TotalAgility] ?? 0);
        var isClassic = ClassicRules.Active;
        lock (bucket.Gate)
        {
            return SkillDelays.GetCooldownGroupMembers(skillNumber)
                .Any(member => bucket.LastUses.TryGetValue(member, out var lastUse) && !SkillDelays.HasPassedForAgility(skillNumber, lastUse, now, agility, isClassic));
        }
    }

    /// <summary>
    /// Checks whether a plug-in cooldown is currently active for the player.
    /// </summary>
    internal static bool IsPlugInCoolingDown(Player player, short key, DateTime now)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return false;
        }

        var bucket = GetBucket(player.GameContext, character);
        lock (bucket.Gate)
        {
            return bucket.PlugInCooldowns.TryGetValue(key, out var state) && now < state.Until;
        }
    }

    /// <summary>
    /// Atomically reserves an in-flight plug-in cast slot if not cooling down or already executing.
    /// </summary>
    internal static bool TryBeginPlugInCast(IGameContext gameContext, Character? character, short key, DateTime now)
    {
        if (character is null)
        {
            return false;
        }

        var bucket = GetBucket(gameContext, character);
        lock (bucket.Gate)
        {
            if (!bucket.PlugInCooldowns.TryGetValue(key, out var state))
            {
                state = new PlugInState();
                bucket.PlugInCooldowns[key] = state;
            }

            if (state.InFlight || now < state.Until)
            {
                return false;
            }

            state.InFlight = true;
            return true;
        }
    }

    /// <summary>
    /// Releases an in-flight plug-in cast slot, recording <paramref name="cooldownUntil"/> only if resources were spent.
    /// </summary>
    internal static void CompletePlugInCast(IGameContext gameContext, Character character, short key, DateTime? cooldownUntil, TimeSpan totalDuration)
    {
        var bucket = GetBucket(gameContext, character);
        lock (bucket.Gate)
        {
            if (!bucket.PlugInCooldowns.TryGetValue(key, out var state))
            {
                state = new PlugInState();
                bucket.PlugInCooldowns[key] = state;
            }

            state.InFlight = false;
            if (cooldownUntil is { } until)
            {
                state.Until = until;
                state.TotalDuration = totalDuration;
            }
        }
    }

    /// <summary>
    /// Gets all active remaining cooldowns for <paramref name="player"/> for client UI synchronization.
    /// </summary>
    public static IReadOnlyList<ActiveCooldownEntry> GetActiveCooldowns(Player player, DateTime utcNow, DateTime? plugInUtcNow = null)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return Array.Empty<ActiveCooldownEntry>();
        }

        var bucket = GetBucket(player.GameContext, character);
        var plugInNow = plugInUtcNow ?? utcNow;
        var merged = new Dictionary<short, (int RemainingMs, int TotalMs)>();

        var agility = (int)(player.Attributes?[Stats.TotalAgility] ?? 0);
        var isClassic = ClassicRules.Active;
        lock (bucket.Gate)
        {
            foreach (var (skillNumber, lastUse) in bucket.LastUses)
            {
                var remaining = SkillDelays.GetRemainingDelayForAgility(skillNumber, lastUse, utcNow, agility, isClassic);
                if (remaining <= TimeSpan.Zero)
                {
                    continue;
                }

                var canonical = SkillDelays.GetCooldownGroupKey(skillNumber);
                var remainingMs = (int)Math.Ceiling(remaining.TotalMilliseconds);
                var totalMs = (int)Math.Ceiling(SkillDelays.GetDelayForAgility(skillNumber, agility, isClassic).TotalMilliseconds);
                if (!merged.TryGetValue(canonical, out var existing) || remainingMs > existing.RemainingMs)
                {
                    merged[canonical] = (remainingMs, Math.Max(totalMs, remainingMs));
                }
            }

            foreach (var (skillKey, state) in bucket.PlugInCooldowns)
            {
                var remaining = state.Until - plugInNow;
                if (remaining <= TimeSpan.Zero)
                {
                    continue;
                }

                var canonical = SkillDelays.GetCooldownGroupKey(skillKey);
                var remainingMs = (int)Math.Ceiling(remaining.TotalMilliseconds);
                var totalMs = (int)Math.Ceiling(state.TotalDuration.TotalMilliseconds);
                if (!merged.TryGetValue(canonical, out var existing) || remainingMs > existing.RemainingMs)
                {
                    merged[canonical] = (remainingMs, Math.Max(totalMs, remainingMs));
                }
            }
        }

        if (merged.Count == 0)
        {
            return Array.Empty<ActiveCooldownEntry>();
        }

        return merged
            .OrderBy(kv => kv.Key)
            .Select(kv => new ActiveCooldownEntry(kv.Key, kv.Value.RemainingMs, kv.Value.TotalMs))
            .ToArray();
    }

    private static CharacterBucket GetBucket(IGameContext gameContext, Character? character)
    {
        var realm = Realms.GetOrCreateValue(gameContext);
        if (character is null)
        {
            return realm.UnboundBucket;
        }

        if (character.Id != Guid.Empty)
        {
            return realm.ByCharacterId.GetOrAdd(character.Id, _ => new CharacterBucket());
        }

        return realm.ByTransientCharacter.GetOrCreateValue(character);
    }

    private sealed class RealmBucket
    {
        public ConcurrentDictionary<Guid, CharacterBucket> ByCharacterId { get; } = new();

        public ConditionalWeakTable<Character, CharacterBucket> ByTransientCharacter { get; } = new();

        public CharacterBucket UnboundBucket { get; } = new();
    }

    private sealed class CharacterBucket
    {
        public object Gate { get; } = new();

        public ConcurrentDictionary<short, DateTime> LastUses { get; } = new();

        public Dictionary<short, PlugInState> PlugInCooldowns { get; } = new();
    }

    private sealed class PlugInState
    {
        public bool InFlight { get; set; }

        public DateTime Until { get; set; }

        public TimeSpan TotalDuration { get; set; }
    }
}
