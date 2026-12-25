// <copyright file="SafeTargetJudge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.AttributeSystem;
using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;

/// <summary>
/// Judges which monsters a player can safely fight (see <see cref="CombatHandler.IsSafeTarget"/>). It reads each value of
/// the player once, when it is needed first, and remembers its answers. So use one judge for all monsters of one decision,
/// and a new one for the next decision.
/// </summary>
/// <param name="player">The player.</param>
internal sealed class SafeTargetJudge(Player player)
{
    /// <summary>
    /// How many levels above its own a bot may still consider a monster: without it, a level-1
    /// character (0 resets, 0 master level) could never engage anything above its nominal level.
    /// The real safety net is the damage/defense/hit-budget math below, not this ceiling, so a
    /// modest headroom is safe.
    /// </summary>
    internal const int LevelHeadroom = 5;

    /// <summary>
    /// The largest share of the bot's maximum health a single average
    /// monster hit may take for the monster to count as safe. Sized so the bot survives several hits
    /// even when a few monsters aggro at once, with the healing handler (potions at 60%) keeping up.
    /// Tightened from 0.20 with the player-meta stat builds: their small health pools mean melee bots
    /// (which stand inside the monster pack) need a bigger margin per hit to survive a swarm.
    /// </summary>
    private const float SafeHitHealthShare = 0.15f;

    /// <summary>
    /// The bot's attack power must exceed the monster's defense by this
    /// factor. Without it a bot picks fights it can barely scratch - e.g. the Vulcanus tank monsters
    /// (defense ~340, health ~100k) shrug off a modestly geared bot's hits, the "fight" lasts minutes,
    /// and the accumulated damage kills the bot even though every single hit it takes looks survivable.
    /// </summary>
    internal const float MinAttackAdvantage = 1.2f;

    /// <summary>
    /// The monster must die within this many net hits of the bot.
    /// The per-hit checks alone let a fighter "safely" besiege a 100k-health tank monster for ten
    /// minutes, until its potions ran dry and it died anyway - the fight length itself is the risk.
    /// At the offline AI's attack pace this bounds a kill to roughly a minute or two.
    /// </summary>
    private const int MaxHitsToKill = 100;

    /// <summary>
    /// How much longer a mastered bot may take to kill a monster which
    /// pays master experience. Master experience is only granted for monsters of at least
    /// <c>GameConfiguration.MinimumMonsterLevelForMasterExperience</c>, and those hold 40.000+ health -
    /// out of reach of the regular hit budget for a bot in the gear it collects from drops, which left
    /// mastered bots hunting monsters that pay them nothing at all. Since a character at the maximum
    /// level earns nothing else either, a long fight it survives beats a quick one worth zero: the
    /// budget is stretched for those monsters only, while the survivability check below is NOT - a bot
    /// still refuses a monster whose hits it cannot take.
    /// </summary>
    private const int MasterHitBudgetFactor = 3;

    /// <summary>
    /// How long the values of a monster are kept, in milliseconds. After that a change by the host counts.
    /// </summary>
    private const long MonsterStatsLifetime = 60_000;

    /// <summary>
    /// The combat-relevant stats of the monster definitions, so the safety checks of hundreds of bots don't re-scan the
    /// attribute lists every tick. An entry goes with its definition, so a reloaded configuration has its own.
    /// </summary>
    private static readonly ConditionalWeakTable<MonsterDefinition, MonsterCombatStats> MonsterStatsCache = [];

    private Dictionary<MonsterDefinition, bool>? _answers;

    private int? _effectiveLevel;
    private float? _defense;
    private float? _maximumHealth;
    private float? _defenseRate;
    private float? _attackPower;
    private bool? _isMastered;

    /// <summary>
    /// Determines whether the player can safely fight the monster.
    /// </summary>
    /// <param name="monster">The monster definition.</param>
    /// <returns><c>true</c>, if the monster is safe to fight.</returns>
    public bool IsSafe(MonsterDefinition monster)
    {
        this._answers ??= [];
        if (!this._answers.TryGetValue(monster, out var isSafe))
        {
            isSafe = this.Judge(monster);
            this._answers.Add(monster, isSafe);
        }

        return isSafe;
    }

    private static MonsterCombatStats GetMonsterCombatStats(MonsterDefinition monster)
    {
        if (MonsterStatsCache.TryGetValue(monster, out var cached) && Environment.TickCount64 - cached.ReadAt < MonsterStatsLifetime)
        {
            return cached;
        }

        float GetValue(AttributeDefinition attribute)
            => monster.Attributes.FirstOrDefault(a => a.AttributeDefinition == attribute)?.Value ?? 0f;

        var averageDamage = (GetValue(Stats.MinimumPhysBaseDmg) + GetValue(Stats.MaximumPhysBaseDmg)) / 2f;
        var stats = new MonsterCombatStats((int)GetValue(Stats.Level), averageDamage, GetValue(Stats.DefenseBase), GetValue(Stats.MaximumHealth), GetValue(Stats.AttackRatePvm), Environment.TickCount64);
        MonsterStatsCache.AddOrUpdate(monster, stats);
        return stats;
    }

    private bool Judge(MonsterDefinition monster)
    {
        if (!BotFairnessRules.IsTargetAllowedForBot(player, monster))
        {
            return false;
        }

        var stats = GetMonsterCombatStats(monster);
        if (stats.Level <= 0 || player.Attributes is not { } attributes)
        {
            return false;
        }

        // Reset-aware: on servers with the reset feature a freshly reset character is nominally a
        // low level again but keeps the strength of its resets - the effective level keeps it from
        // being locked out of the maps it just hunted on. The headroom (<see cref="LevelHeadroom"/>)
        // lets a low-level character fight monsters a few levels above its own.
        this._effectiveLevel ??= BotResetHandler.GetEffectiveLevel(player);
        if (stats.Level > this._effectiveLevel + LevelHeadroom)
        {
            return false;
        }

        this._defense ??= attributes[Stats.DefensePvm];
        this._maximumHealth ??= attributes[Stats.MaximumHealth];
        var netHit = Math.Max(0f, stats.AverageDamage - this._defense.Value) * this.GetExpectedHitShare(stats.AttackRate);
        if (netHit > SafeHitHealthShare * Math.Max(1f, this._maximumHealth.Value))
        {
            return false;
        }

        var attackPower = this._attackPower ??= this.GetAttackPower();
        if (attackPower <= stats.Defense * MinAttackAdvantage)
        {
            return false;
        }

        return (attackPower - stats.Defense) * this.GetHitBudget(stats.Level) >= stats.Health;
    }

    /// <summary>
    /// How much of the monster's average hit actually lands on the bot, over time: the engine rolls
    /// every monster swing against the bot's defense rate (see the hit chance in
    /// <see cref="AttackableExtensions"/>), so an agility-based character tanks by DODGING, not by
    /// soaking. Judging its safety by the raw hit alone declared every such build too squishy for
    /// anything past the starter maps - and left the whole caster population stuck on Lorencia.
    /// The dodge credit is capped (a bot must not bet its life on a lucky evade streak).
    /// </summary>
    private float GetExpectedHitShare(float monsterAttackRate)
    {
        const float minimumAssumedHitChance = 0.25f;
        if (monsterAttackRate <= 0f)
        {
            return 1f;
        }

        var defenseRate = this._defenseRate ??= player.GetDefenseRatePvm();
        var hitChance = defenseRate < monsterAttackRate ? 1f - (defenseRate / monsterAttackRate) : 0.03f;
        return Math.Clamp(hitChance, minimumAssumedHitChance, 1f);
    }

    /// <summary>
    /// A rough estimate of the bot's punch: its best base damage kind (physical for fighters, wizardry
    /// for casters, curse for summoners) plus the strongest attack skill it has learned - enough to tell
    /// apart "kills this monster at a reasonable pace" from "barely scratches it".
    /// </summary>
    private float GetAttackPower()
    {
        if (player.Attributes is not { } attributes)
        {
            return 0f;
        }

        var physical = (attributes[Stats.MinimumPhysBaseDmg] + attributes[Stats.MaximumPhysBaseDmg]) / 2f;

        // The Min/Max wizardry damage is what a caster actually hits with (energy feeds it, see the
        // class attribute relations); Stats.WizardryBaseDmg is only the bonus channel of the staff's
        // rise - reading it made every caster look like it had no offense at all, so it never passed
        // the checks below for anything but the starter maps and stayed there forever.
        var wizardry = (attributes[Stats.MinimumWizBaseDmg] + attributes[Stats.MaximumWizBaseDmg]) / 2f;
        var curse = (attributes[Stats.MinimumCurseBaseDmg] + attributes[Stats.MaximumCurseBaseDmg]) / 2f;
        var skillDamage = 0;
        foreach (var entry in player.SkillList?.Skills ?? [])
        {
            if (entry.Skill is { AttackDamage: > 0 } skill && skill.AttackDamage > skillDamage)
            {
                skillDamage = skill.AttackDamage;
            }
        }

        return Math.Max(physical, Math.Max(wizardry, curse)) + skillDamage;
    }

    /// <summary>
    /// The number of net hits the bot may take to kill the monster (see <see cref="MaxHitsToKill"/>),
    /// stretched by <see cref="MasterHitBudgetFactor"/> for a mastered bot fighting a monster which
    /// actually pays it master experience (see <see cref="MasterHitBudgetFactor"/>).
    /// </summary>
    private int GetHitBudget(int monsterLevel)
    {
        var configuration = player.GameContext.Configuration;
        this._isMastered ??= player.SelectedCharacter?.CharacterClass?.IsMasterClass == true
                              && (player.Attributes?[Stats.Level] ?? 0) >= configuration.MaximumLevel;

        return this._isMastered.Value && monsterLevel >= configuration.MinimumMonsterLevelForMasterExperience
            ? MaxHitsToKill * MasterHitBudgetFactor
            : MaxHitsToKill;
    }
}
