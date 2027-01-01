// <copyright file="SkillDelays.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Frozen;

/// <summary>
/// The skills' delays (cooldowns) which the server checks, as in classic MU (CheckSkillDelay): a skill with a delay can't
/// be used again before its delay has passed. The values are the delays of the Season 6/9 server suites; skills
/// without an entry have no delay. Chain Drive (and its master skills) is left out: the client sends two hits for one
/// cast (at two keys of its action), so a 700 ms delay would refuse its second hit.
/// </summary>
public static class SkillDelays
{
    /// <summary>
    /// The part of a delay which has to pass before the skill may be used again. It is a bit less than the full delay,
    /// so that a cast which reaches the server earlier than the previous one (network jitter) isn't refused.
    /// </summary>
    public const double ToleranceFactor = 0.8;

    private static readonly FrozenDictionary<short, int> DelaysInMilliseconds = new Dictionary<short, int>
    {
        [62] = 10_000, // Earthshake
        [63] = 30_000, // Summon
        [65] = 5_000, // Electric Spike
        [76] = 1_500, // Plasma Storm
        [217] = 5_000, // Damage Reflection
        [218] = 5_000, // Berserker
        [221] = 4_000, // Weakness
        [222] = 4_000, // Innovation
        [223] = 4_000, // Explosion
        [224] = 4_000, // Requiem
        [225] = 4_000, // Pollution
        [264] = 700, // Dragon Roar
        [265] = 3_000, // Dragon Slasher
        [270] = 1_200, // Phoenix Shot
        [344] = 10_000, // Blood Storm
        [346] = 10_000, // Blood Storm Strengthener
        [425] = 3_000, // Cure
        [426] = 10_000, // Party Healing
        [427] = 10_000, // Poison Arrow
        [429] = 10_000, // Party Healing Strengthener
        [430] = 3_000, // Bless
        [433] = 3_000, // Bless Strengthener
        [434] = 10_000, // Poison Arrow Strengthener
        [441] = 200, // Infinity Arrow Strengthener
        [459] = 4_000, // Weakness Strengthener
        [460] = 4_000, // Innovation Strengthener
        [461] = 10_000, // Blind
        [463] = 10_000, // Blind Strengthener
        [469] = 5_000, // Berserker Strengthener
        [470] = 5_000, // Berserker Proficiency
        [472] = 5_000, // Berserker Mastery
        [495] = 10_000, // Earth Prison
        [497] = 10_000, // Earth Prison Strengthener
        [512] = 10_000, // Earthshake Strengthener
        [516] = 10_000, // Earthshake Mastery
        [519] = 5_000, // Electric Spark Strengthener
        [521] = 60_000, // Iron Defense
        [524] = 60_000, // Iron Defense Strengthener
        [560] = 700, // Dragon Roar Strengthener
        [561] = 700, // Dragon Roar Mastery
        [564] = 3_000, // Dragon Slasher Strengthener
        [565] = 120_000, // Blood Howling
        [566] = 3_000, // Dragon Slasher Mastery
        [567] = 120_000, // Blood Howling Strengthener
        [618] = 60_000, // Spell of Protection
        [619] = 60_000, // Spell of Restriction
        [620] = 120_000, // Spell of Pursuit
        [621] = 60_000, // Shield-Burn

        // HNMO's own skills, the same times as in the clients' list (new-skills.json).
        [700] = 3_000, // Earth Splitter
        [701] = 2_000, // Blood Slash
        [702] = 30_000, // Iron Guard
        [703] = 5_000, // Charge
        [704] = 3_000, // Ice Dragon
        [705] = 5_000, // Meteor Rain
        [706] = 4_000, // Thunder Cage
        [707] = 60_000, // Mana Shield
        [708] = 2_000, // Phoenix Arrow
        [709] = 4_000, // Frost Arrow Rain
        [710] = 20_000, // Forest Blessing
        [711] = 10_000, // Spirit Wolf
        [712] = 3_000, // Chain Lightning Blade
        [713] = 3_000, // Flame Whirl
        [714] = 30_000, // Twin Power
        [715] = 6_000, // Heaven Sword
        [716] = 3_000, // Shadow Ravens
        [717] = 30_000, // War Command
        [718] = 8_000, // Earth Stomp
        [719] = 5_000, // Royal Beam
        [720] = 4_000, // Poison Soul
        [721] = 10_000, // Little Demon
        [722] = 10_000, // Weakening Curse
        [723] = 3_000, // Soul Drain
        [724] = 2_000, // Dragon Fist
        [725] = 3_000, // Whirl Kicks
        [726] = 30_000, // Iron Body
        [727] = 8_000, // Quake Fist
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<short, short> CooldownGroupReplacements = new Dictionary<short, short>
    {
        [346] = 344, // Blood Storm Strengthener -> Blood Storm
        [429] = 426, // Party Healing Strengthener -> Party Healing
        [433] = 430, // Bless Strengthener -> Bless
        [434] = 427, // Poison Arrow Strengthener -> Poison Arrow
        [459] = 221, // Weakness Strengthener -> Weakness
        [460] = 222, // Innovation Strengthener -> Innovation
        [463] = 461, // Blind Strengthener -> Blind
        [469] = 218, // Berserker Strengthener -> Berserker
        [470] = 218, // Berserker Proficiency -> Berserker
        [472] = 218, // Berserker Mastery -> Berserker
        [497] = 495, // Earth Prison Strengthener -> Earth Prison
        [512] = 62, // Earthshake Strengthener -> Earthshake
        [516] = 62, // Earthshake Mastery -> Earthshake
        [519] = 65, // Electric Spark Strengthener -> Electric Spike
        [524] = 521, // Iron Defense Strengthener -> Iron Defense
        [560] = 264, // Dragon Roar Strengthener -> Dragon Roar
        [561] = 264, // Dragon Roar Mastery -> Dragon Roar
        [564] = 265, // Dragon Slasher Strengthener -> Dragon Slasher
        [566] = 265, // Dragon Slasher Mastery -> Dragon Slasher
        [567] = 565, // Blood Howling Strengthener -> Blood Howling
    }.ToFrozenDictionary();

    private static readonly FrozenDictionary<short, short[]> CooldownGroupsByKey = DelaysInMilliseconds.Keys
        .GroupBy(GetCooldownGroupKey)
        .ToDictionary(g => g.Key, g => g.ToArray())
        .ToFrozenDictionary();

    /// <summary>
    /// Gets all skill numbers that have a server-enforced delay.
    /// </summary>
    public static IEnumerable<short> AllDelayedSkills => DelaysInMilliseconds.Keys;

    /// <summary>
    /// Gets the delay of a skill.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns>The delay; <see cref="TimeSpan.Zero"/> for a skill without delay.</returns>
    public static TimeSpan GetDelay(short skillNumber)
        => DelaysInMilliseconds.TryGetValue(skillNumber, out var delay) ? TimeSpan.FromMilliseconds(delay) : TimeSpan.Zero;

    /// <summary>
    /// Gets the canonical cooldown group key for a skill (strengtheners/masteries share their base delayed skill's cooldown).
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns>The canonical skill number.</returns>
    public static short GetCooldownGroupKey(short skillNumber)
        => CooldownGroupReplacements.TryGetValue(skillNumber, out var baseSkill) ? baseSkill : skillNumber;

    /// <summary>
    /// Gets all skill numbers in the same cooldown group as <paramref name="skillNumber"/>.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns>The skill numbers sharing this cooldown group.</returns>
    public static IReadOnlyList<short> GetCooldownGroupMembers(short skillNumber)
    {
        var key = GetCooldownGroupKey(skillNumber);
        return CooldownGroupsByKey.TryGetValue(key, out var members) ? members : [skillNumber];
    }

    /// <summary>
    /// Determines whether a skill which was last used at <paramref name="lastUse"/> may be used at <paramref name="now"/>.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="lastUse">The time of the last use, if any.</param>
    /// <param name="now">The current time.</param>
    /// <returns><c>true</c> if the skill may be used.</returns>
    public static bool HasPassed(short skillNumber, DateTime? lastUse, DateTime now)
    {
        var delay = GetDelay(skillNumber);
        return lastUse is null || delay <= TimeSpan.Zero || now - lastUse.Value >= delay * ToleranceFactor;
    }

    /// <summary>
    /// Gets the remaining full client-display delay for a skill which was last used at <paramref name="lastUse"/>.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="lastUse">The time of the last use, if any.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The remaining delay, or <see cref="TimeSpan.Zero"/> when ready.</returns>
    public static TimeSpan GetRemainingDelay(short skillNumber, DateTime? lastUse, DateTime now)
        => GetRemainingDelayForAgility(skillNumber, lastUse, now, agility: 0, isClassic: true);

    /// <summary>
    /// Gets the delay of a skill adjusted for the character's total Agility.
    /// Classic keeps the fixed base delay unchanged; other seasons reduce the wait smoothly down to a 50% floor.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="agility">The character's total Agility.</param>
    /// <param name="isClassic">Whether the realm runs Classic rules (no Agility reduction).</param>
    /// <returns>The effective delay; <see cref="TimeSpan.Zero"/> for a skill without delay.</returns>
    public static TimeSpan GetDelayForAgility(short skillNumber, int agility, bool isClassic = false)
    {
        var baseDelay = GetDelay(skillNumber);
        if (baseDelay <= TimeSpan.Zero || isClassic || agility <= 0)
        {
            return baseDelay;
        }

        // Smooth bounded reduction: 0 Agility -> 100%, 5000+ Agility -> 50% floor (never 0 ms spam).
        var factor = Math.Clamp(1.0 - (agility / 10_000.0), 0.5, 1.0);
        return TimeSpan.FromMilliseconds(Math.Max(1.0, baseDelay.TotalMilliseconds * factor));
    }

    /// <summary>
    /// Determines whether a skill which was last used at <paramref name="lastUse"/> may be used at <paramref name="now"/>,
    /// taking the character's Agility into account on non-Classic realms.
    /// </summary>
    public static bool HasPassedForAgility(short skillNumber, DateTime? lastUse, DateTime now, int agility, bool isClassic = false)
    {
        var delay = GetDelayForAgility(skillNumber, agility, isClassic);
        return lastUse is null || delay <= TimeSpan.Zero || now - lastUse.Value >= delay * ToleranceFactor;
    }

    /// <summary>
    /// Gets the remaining full client-display delay for a skill which was last used at <paramref name="lastUse"/>,
    /// taking the character's Agility into account on non-Classic realms.
    /// </summary>
    public static TimeSpan GetRemainingDelayForAgility(short skillNumber, DateTime? lastUse, DateTime now, int agility, bool isClassic = false)
    {
        var delay = GetDelayForAgility(skillNumber, agility, isClassic);
        if (lastUse is null || delay <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var remaining = (lastUse.Value + delay) - now;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
