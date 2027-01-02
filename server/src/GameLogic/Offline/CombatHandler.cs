// <copyright file="CombatHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>
/// Handles combat logic including target selection, attacks, combo attacks, and skill usage.
/// </summary>
public sealed class CombatHandler
{
    private const byte DefaultRange = 1;
    private const byte BowRange = 6;

    /// <summary>
    /// Targets are within one hunting range of the origin; a competing bot is within one hunting range
    /// of a target. The lookup therefore needs twice the hunting range to see every competitor.
    /// </summary>
    private const int CompetitorLookupRangeFactor = 2;

    /// <summary>
    /// The long range counter attack reaches up to this multiple of the hunting range (around the
    /// player), the same limit as the self-defense against a player.
    /// </summary>
    private const int CounterAttackRangeFactor = 2;

    /// <summary>Item group of the Horn of Fenrir, the pet behind <see cref="DamageType.Fenrir"/>.</summary>
    private const byte FenrirItemGroup = 13;

    /// <summary>Item number of the Horn of Fenrir within <see cref="FenrirItemGroup"/>.</summary>
    private const short FenrirItemNumber = 37;

    private const int ComboFinisherDelayTicks = 3;
    private const int InterSkillDelayTicks = 1;
    private const int MinComboSkillCount = 3;

    /// <summary>After this many consecutive failed approaches the target counts as unreachable.</summary>
    private const int MaxApproachFailures = 3;

    /// <summary>
    /// A skill scoring at least this share of the best score counts as equally good, and reach decides
    /// between them. Deliberately narrow: it is meant to level out the flat bonus of comparable spells,
    /// not to trade away a skill which is genuinely stronger.
    /// </summary>
    private const float EquivalentSkillScoreShare = 0.9f;

    /// <summary>
    /// How many monsters an area skill is credited with at most. A pack does make one worth more than a
    /// single-target skill, but not without bound - the extra targets are usually spread over the area,
    /// and not all of them are actually caught.
    /// </summary>
    private const int MaxScoredAreaTargets = 5;

    /// <summary>The distance around the current target within which monsters count as one pack.</summary>
    private const int AreaSkillClusterRange = 3;

    private const short DrainLifeBaseSkillId = 214;
    private const short DrainLifeStrengthenerSkillId = 458;
    private const short DrainLifeMasterySkillId = 462;

    /// <summary>How long an unreachable target is ignored before it may be considered again.</summary>
    private static readonly TimeSpan UnreachableTargetBlacklistDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long continuous attacks against a target may receive no answer at all (neither hit nor miss)
    /// before the target is temporarily excluded (e.g. stuck behind an obstacle or silently rejected).
    /// </summary>
    private static readonly TimeSpan NoAnswerTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long continuous attacks against a target may receive only misses (<see cref="HitInfo.TotalDamage"/> == 0)
    /// with zero real damage hits before the target is temporarily excluded.
    /// </summary>
    private static readonly TimeSpan MissOnlyTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// If no attack attempt occurred within this gap (e.g. stunned, buffing, walking, or paused),
    /// both timers reset and start fresh instead of dropping the target on the next swing.
    /// </summary>
    private static readonly TimeSpan AttackAttemptGapReset = TimeSpan.FromSeconds(3);

    /// <summary>How long a target excluded for taking no real damage is ignored.</summary>
    private static readonly TimeSpan NoDamageHitExcludeDuration = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long a monster's hit keeps it a target of the long range counter attack. Like the web
    /// client's auto play: a monster that keeps attacking stays a target, one that stopped is let go.
    /// </summary>
    private static readonly TimeSpan CounterAttackMemory = TimeSpan.FromSeconds(5);

    private static readonly TargetedSkillDefaultPlugin DefaultPlugin = new();

    private readonly OfflinePlayer _player;
    private readonly IMuHelperSettings? _config;
    private readonly MovementHandler _movementHandler;
    private readonly ConditionalSkillSlot[] _conditionalSkillSlots;

    private IAttackable? _currentTarget;

    /// <summary>Gets the currently locked combat target (exposed for tests).</summary>
    internal IAttackable? CurrentTarget => this._currentTarget;
    private int _nearbyMonsterCount;
    private int _targetsAroundCurrent = 1;
    private int _currentComboStep;
    private int _skillCooldownTicks;
    private int _approachFailures;
    private ConcurrentDictionary<ushort, DateTime>? _excludedTargets;
    private List<ushort>? _expiredExclusionScratch;
    private readonly List<IAttackable> _targetsBuffer = new();
    private ushort _noHitTargetId;
    private DateTime _noHitSinceUtc = DateTime.MinValue;
    private DateTime _lastAnswerSinceUtc = DateTime.MinValue;
    private DateTime _lastAttackAttemptUtc = DateTime.MinValue;
    private SkillEntry? _tickBestSkill;
    private bool _tickBestSkillComputed;

    private DateTime _engageAtUtc = DateTime.MinValue;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="CombatHandler"/> class.
    /// </summary>
    /// <param name="player">The offline player.</param>
    /// <param name="config">The auto-play helper settings.</param>
    /// <param name="movementHandler">The movement handler.</param>
    public CombatHandler(OfflinePlayer player, IMuHelperSettings? config, MovementHandler movementHandler)
        : this(player, config, movementHandler, TimeProvider.System)
    {
    }

    internal CombatHandler(OfflinePlayer player, IMuHelperSettings? config, MovementHandler movementHandler, TimeProvider timeProvider)
    {
        this._player = player;
        this._config = config;
        this._movementHandler = movementHandler;
        this._timeProvider = timeProvider;
        this._conditionalSkillSlots = config is null ? [] :
        [
            new ConditionalSkillSlot(config.ActivationSkill1Id, config.Skill1UseTimer, config.DelayMinSkill1, config.Skill1UseCondition, config.Skill1ConditionAttacking, config.Skill1SubCondition),
            new ConditionalSkillSlot(config.ActivationSkill2Id, config.Skill2UseTimer, config.DelayMinSkill2, config.Skill2UseCondition, config.Skill2ConditionAttacking, config.Skill2SubCondition),
        ];
        this._player.AttackAnswered = this.RecordAttackAnswer;
        this._player.IsTargetExcluded = this.IsTargetExcluded;
    }

    /// <summary>
    /// Gets the remaining skill cooldown ticks.
    /// </summary>
    public int SkillCooldownTicks => this._skillCooldownTicks;

    /// <summary>
    /// Gets the hunting range in tiles.
    /// </summary>
    public byte HuntingRange => CalculateHuntingRange(this._config);

    /// <summary>
    /// Gets the position to hunt around. Dynamic so bots can roam between hunting grounds.
    /// </summary>
    private Point OriginPosition => this._player.HuntingOrigin;

    /// <summary>
    /// Gets a value indicating whether this session animates a server-side bot rather than the offline
    /// session of a real player. Bots trade a bit of hunting efficiency for looking human (reaction
    /// delay, target spread); a player's offline session must behave exactly as it did before the bots
    /// moved into this handler.
    /// </summary>
    private bool IsBot => this._player.Account?.IsBot == true;

    /// <summary>
    /// Calculates the hunting range in tiles from the specified configuration.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <returns>The hunting range.</returns>
    public static byte CalculateHuntingRange(IMuHelperSettings? config)
    {
        if (config is null)
        {
            return DefaultRange;
        }

        return (byte)Math.Max(DefaultRange, config.HuntingRange);
    }

    /// <summary>
    /// Determines whether the monster is one the bot can fight without dying, judged by the monster's
    /// REAL combat stats instead of its nominal level: the average hit it lands (its base damage minus
    /// the bot's PvM defense, the same subtraction the damage formula applies) must not exceed
    /// <see cref="SafeHitHealthShare"/> of the bot's maximum health. A monster's level says nothing
    /// about its punch - the high-end maps (Swamp of Calmness, LaCleon, the event fortresses) field
    /// "level ~120" monsters which hit for 1000-2300 base damage, several times what regular maps'
    /// monsters of the same level deal - so a level cap sent high-level bots in modest gear straight
    /// into a death loop there. Judging by damage also scales naturally with equipment: better armor
    /// raises the bot's defense and unlocks tougher maps, exactly like it does for a real player.
    /// The bot's own offense must in turn exceed the monster's defense (<see cref="SafeTargetJudge.MinAttackAdvantage"/>),
    /// so it never besieges a tank monster it can barely scratch, and the monster's level must not
    /// exceed the bot's own by more than <see cref="SafeTargetJudge.LevelHeadroom"/> (on reset servers: its reset-aware
    /// effective level, see <see cref="BotResetHandler.GetEffectiveLevel"/>).
    /// Shared by the combat AI and the bot navigator, so a bot never stops travelling for (or engages)
    /// a monster it should not fight.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="monster">The monster definition.</param>
    public static bool IsSafeTarget(Player player, MonsterDefinition monster) => new SafeTargetJudge(player).IsSafe(monster);

    /// <summary>
    /// Decrements the skill cooldown counter by one tick.
    /// </summary>
    public void DecrementCooldown()
    {
        if (this._skillCooldownTicks > 0)
        {
            this._skillCooldownTicks--;
        }
    }

    /// <summary>
    /// Performs combat attacks on targets.
    /// </summary>
    public async ValueTask PerformAttackAsync()
    {
        var previousTarget = this._currentTarget;
        this.RefreshTarget();

        if (this._currentTarget is null)
        {
            return;
        }

        // A human doesn't strike the very same instant a new target appears: give each fresh target a
        // small randomized reaction delay (the bot faces it, then engages) - the perfectly metronomic
        // instant-strike cadence is one of the clearest bot giveaways. Only bots pay for the disguise:
        // a player's own offline session must hunt exactly as fast as it always did.
        if (this.IsBot)
        {
            var now = this._timeProvider.GetUtcNow().UtcDateTime;
            if (!ReferenceEquals(previousTarget, this._currentTarget))
            {
                this._engageAtUtc = now + this.ShortenForTestRun(TimeSpan.FromMilliseconds(Rand.NextInt(250, 900)));
            }

            if (now < this._engageAtUtc)
            {
                this._player.Rotation = this._player.GetDirectionTo(this._currentTarget);
                return;
            }
        }

        byte attackRange = this.GetEffectiveAttackRange();
        var hasLineOfSight = this._player.HasLineOfSightTo(this._currentTarget);
        if (!this.IsTargetInAttackRange(this._currentTarget, attackRange) || !hasLineOfSight)
        {
            var isCounterAttack = ReferenceEquals(this._currentTarget, this.GetCounterAttackTarget());
            var stopRange = hasLineOfSight ? attackRange : DefaultRange;
            if (await this._movementHandler.MoveCloserToTargetAsync(this._currentTarget, stopRange, isCounterAttack).ConfigureAwait(false))
            {
                this._approachFailures = 0;
            }
            else if (++this._approachFailures >= MaxApproachFailures)
            {
                // The target is in (Euclidean) range but no walkable path leads to it - e.g. a monster
                // across a wall or river. Blacklist it briefly and drop it, so the bot picks another
                // target (or moves on) instead of standing in front of the obstacle forever.
                var now = this._timeProvider.GetUtcNow().UtcDateTime;
                this.ExcludeTarget(this._currentTarget.Id, UnreachableTargetBlacklistDuration, now);
                this.ClearCurrentTargetAndNoHitState();
                this._approachFailures = 0;
            }

            return;
        }

        this._approachFailures = 0;

        if (this._config?.UseCombo == true)
        {
            await this.ExecuteComboAttackAsync().ConfigureAwait(false);
        }
        else
        {
            await this.ExecuteAttackAsync(this._currentTarget).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Performs health recovery through Drain Life attacks if configured.
    /// </summary>
    public async ValueTask PerformDrainLifeRecoveryAsync()
    {
        if (this._config is null || this._player.Attributes is null || !this._config.UseDrainLife)
        {
            return;
        }

        double maxHp = this._player.Attributes[Stats.MaximumHealth];
        if (maxHp <= 0)
        {
            return;
        }

        double hp = this._player.Attributes[Stats.CurrentHealth];
        int hpPercent = (int)(hp * 100.0 / maxHp);
        if (hpPercent <= this._config.HealThresholdPercent)
        {
            var drainSkill = this.FindDrainLifeSkill();
            if (drainSkill is not null)
            {
                this.RefreshTarget();
                if (this._currentTarget is not null && this._player.HasLineOfSightTo(this._currentTarget))
                {
                    await this.ExecuteAttackAsync(this._currentTarget, drainSkill, false).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Counts the monsters standing close enough to the target to be caught by an area skill aimed at it.
    /// This is what decides whether the bot swings around itself or picks its single-target skill - the
    /// hunting range is far too wide an area to answer that: it holds every monster of the ground.
    /// </summary>
    private static int CountPackAround(IAttackable? target, List<IAttackable> targets)
    {
        if (target is null)
        {
            return 1;
        }

        return targets.Count(m => m.GetDistanceTo(target) <= AreaSkillClusterRange);
    }

    private async ValueTask ExecuteAttackAsync(IAttackable target)
    {
        var skill = this.SelectAttackSkill();
        if (skill == null && this._config?.FallbackBasicAttack != true)
        {
            return;
        }

        await this.ExecuteAttackAsync(target, skill, false).ConfigureAwait(false);
    }

    private async ValueTask ExecuteAttackAsync(IAttackable target, SkillEntry? skillEntry, bool isCombo)
    {
        // Last line of defense for the "bot must never become an outlaw" invariant: no strike ever
        // leaves this handler against a player who isn't a legal PvP target right now.
        if (target is Player playerTarget && !BotPvpRules.IsLegalPvpTarget(this._player, playerTarget))
        {
            return;
        }

        if (this._player.IsAtSafezone() && this._player.CurrentMiniGame is null)
        {
            // No hit counts from there; it would only stand in town and swing at the monsters outside.
            return;
        }

        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        this._player.Rotation = this._player.GetDirectionTo(target);
        this._player.LastAttackUtc = now;
        this.RecordAttackAttempt(target.Id, now);

        if (skillEntry?.Skill is not { } skill)
        {
            await this.ExecutePhysicalAttackAsync(target).ConfigureAwait(false);
            this.CheckNoDamageHitTimeout(target, now);
            return;
        }

        if (skill.SkillType is SkillType.AreaSkillAutomaticHits or SkillType.AreaSkillExplicitTarget or SkillType.AreaSkillExplicitHits)
        {
            await this.ExecuteAreaSkillAttackAsync(target, skillEntry, isCombo).ConfigureAwait(false);
        }
        else
        {
            await this.ExecuteTargetedSkillAttackAsync(target, skill).ConfigureAwait(false);
        }

        this.CheckNoDamageHitTimeout(target, now);
    }

    private void RefreshTarget()
    {
        // The best-skill choice is cached for the duration of one tick (it is needed for both the range
        // check and the actual attack); a new tick starts with a fresh choice.
        this._tickBestSkill = null;
        this._tickBestSkillComputed = false;

        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        this.PruneExpiredExclusions(now);

        // Self-defense has priority over farming: a player who recently attacked this bot becomes the
        // target, as long as they are still viable and anywhere near. Without this the bot placidly
        // keeps hitting monsters while a player kills it. The aggressor memory only sets the PRIORITY,
        // though - whether the bot may actually strike is decided by BotPvpRules per attack: the grudge
        // outlives the game's self-defense window, and striking outside of it would turn the bot into
        // an outlaw (see BotPvpRules.IsLegalPvpTarget).
        if (this._config?.UseSelfDefense == true
            && this._player.RecentAggressor is { } aggressor
            && aggressor.IsInRange(this._player.Position, this.HuntingRange * 2)
            && !this.IsTargetExcluded(aggressor.Id, now)
            && BotPvpRules.IsLegalPvpTarget(this._player, aggressor))
        {
            this._currentTarget = aggressor;
            return;
        }

        if (this._currentTarget is { } t && !this.IsTargetStillValid(t, now))
        {
            this.ClearCurrentTargetAndNoHitState();
        }

        var targets = this._targetsBuffer;
        targets.Clear();
        this.FillAttackableTargetsInHuntingRange(targets);

        if (this._currentTarget is Monster lockedMonster
            && this._player.GetDistanceTo(lockedMonster) >= 5
            && HasMoreThanThirtyPercentHealth(lockedMonster))
        {
            Monster? meleeThreat = null;
            double meleeThreatDistance = double.MaxValue;
            for (var i = 0; i < targets.Count; i++)
            {
                if (targets[i] is not Monster m || ReferenceEquals(m, lockedMonster))
                {
                    continue;
                }

                var dist = m.GetDistanceTo(this._player);
                if (dist > 2 || dist >= meleeThreatDistance)
                {
                    continue;
                }

                if (this.IsTargetExcluded(m.Id, now) || !this._player.HasLineOfSightTo(m))
                {
                    continue;
                }

                meleeThreat = m;
                meleeThreatDistance = dist;
            }

            if (meleeThreat is not null)
            {
                this._currentTarget = meleeThreat;
            }
        }

        if (this._currentTarget is null
            && this.IsBot
            && Bots.BotTeamPlay.GetSharedTarget(this._player) is { } sharedTarget
            && targets.Contains(sharedTarget)
            && !this.IsTargetExcluded(sharedTarget.Id, now))
        {
            // A group fights one monster after the other: the one the player fights comes first.
            this._currentTarget = sharedTarget;
        }

        if (this._currentTarget is null
            && this.GetCounterAttackTarget() is { } counterAttackTarget
            && !this.IsTargetExcluded(counterAttackTarget.Id, now))
        {
            // Long range counter attack: a monster that is hitting the player is fought back first,
            // even when it stands outside of the hunting range (e.g. an archer shooting from afar).
            this._currentTarget = counterAttackTarget;
        }

        if (this._currentTarget is null)
        {
            // The competitor lookup is a second area-of-interest query, so it only runs when a new target
            // is actually needed - not on every tick of a fight. The counts below stay unfiltered: claimed
            // monsters are still part of the pack an area skill hits.
            var pool = this.IsBot ? this.PreferUnclaimedTargets(targets) : targets;

            // A bot chooses randomly among the two nearest candidates instead of strictly the nearest
            // one: with many bots on one ground, deterministic nearest-first makes them all dogpile the
            // same monster and roam as a pack, which looks distinctly bot-like and wastes damage on
            // overkill. A player's own offline session keeps hitting the nearest monster - it is his
            // character's hunting efficiency, not a crowd to camouflage.
            // Prefer visible targets first across the unclaimed pool, then the full pool, so a visible
            // claimed monster is chosen over a hidden unclaimed one. Only when nothing is visible does
            // it fall back to the nearest hidden (non-excluded) target so PerformAttackAsync can approach it.
            this._currentTarget = this.SelectNearestEligibleTarget(pool, now, this.IsBot, requireLineOfSight: true);
            if (this._currentTarget is null && !ReferenceEquals(pool, targets))
            {
                this._currentTarget = this.SelectNearestEligibleTarget(targets, now, this.IsBot, requireLineOfSight: true);
            }

            if (this._currentTarget is null)
            {
                this._currentTarget = this.SelectNearestEligibleTarget(pool, now, this.IsBot, requireLineOfSight: false);
                if (this._currentTarget is null && !ReferenceEquals(pool, targets))
                {
                    this._currentTarget = this.SelectNearestEligibleTarget(targets, now, this.IsBot, requireLineOfSight: false);
                }
            }
        }

        this._nearbyMonsterCount = targets.Count;
        this._targetsAroundCurrent = CountPackAround(this._currentTarget, targets);
    }

    /// <summary>
    /// Prefers monsters no other bot outside the party is already hunting. If every monster in range is
    /// contested, the ground is saturated - sharing it beats standing around, so the original list is
    /// kept and the bot still fights. Only used to choose a new target; it does not influence the
    /// monster counts used for the area skill decisions.
    /// </summary>
    private List<IAttackable> PreferUnclaimedTargets(List<IAttackable> targets)
    {
        var competitorSpots = this.GetNearbyCompetitorSpots();
        if (competitorSpots.Count == 0)
        {
            return targets;
        }

        var unclaimed = targets
            .Where(t => t is not Monster monster || !HuntingSpotOccupancy.IsMonsterClaimed(monster.Position, competitorSpots, this.HuntingRange))
            .ToList();
        return unclaimed.Count > 0 ? unclaimed : targets;
    }

    private IReadOnlyList<HuntingSpot> GetNearbyCompetitorSpots()
    {
        if (this._player.CurrentMap is not { } map)
        {
            return [];
        }

        var nearby = map.GetAttackablesInRange(this.OriginPosition, this.HuntingRange * CompetitorLookupRangeFactor);
        return HuntingSpotOccupancy.GetCompetitorSpots(this._player, nearby.OfType<Player>(), map.Definition.Number);
    }

    private IEnumerable<Monster> GetAttackableMonstersInHuntingRange()
    {
        if (this._player.CurrentMap is not { } map)
        {
            return [];
        }

        return map.GetAttackablesInRange(this.OriginPosition, this.HuntingRange)
            .OfType<Monster>()
            .Where(this.IsMonsterAttackable);
    }

    /// <summary>
    /// The regular target pool are the attackable monsters; inside a mini game which allows player
    /// killing (Chaos Castle) the other participants join it - there everyone is opposition, and a
    /// bot which placidly farms monsters while being cut down would be the obvious odd one out.
    /// </summary>
    private void FillAttackableTargetsInHuntingRange(List<IAttackable> buffer)
    {
        if (this._player.CurrentMap is not { } map)
        {
            return;
        }

        var freeForAll = this._player.CurrentMiniGame is { AllowPlayerKilling: true };
        foreach (var attackable in map.GetAttackablesInRange(this.OriginPosition, this.HuntingRange))
        {
            if (attackable is Monster monster)
            {
                if (this.IsMonsterAttackable(monster))
                {
                    buffer.Add(monster);
                }
            }
            else if (freeForAll && attackable is Player player && this.IsEventRivalAttackable(player))
            {
                buffer.Add(player);
            }
        }
    }

    private IAttackable? SelectNearestEligibleTarget(List<IAttackable> pool, DateTime now, bool pickFromTopTwo, bool requireLineOfSight)
    {
        IAttackable? first = null;
        double firstDist = double.MaxValue;
        IAttackable? second = null;
        double secondDist = double.MaxValue;

        for (var i = 0; i < pool.Count; i++)
        {
            var candidate = pool[i];
            if (this.IsTargetExcluded(candidate.Id, now))
            {
                continue;
            }

            var dist = candidate.GetDistanceTo(this._player);
            if (pickFromTopTwo)
            {
                if (dist >= secondDist)
                {
                    continue;
                }
            }
            else if (dist >= firstDist)
            {
                continue;
            }

            // Wall check runs only after the cheaper exclusion and distance bounds checks.
            if (requireLineOfSight && !this._player.HasLineOfSightTo(candidate))
            {
                continue;
            }

            if (dist < firstDist)
            {
                second = first;
                secondDist = firstDist;
                first = candidate;
                firstDist = dist;
            }
            else if (pickFromTopTwo && dist < secondDist)
            {
                second = candidate;
                secondDist = dist;
            }
        }

        if (!pickFromTopTwo || second is null)
        {
            return first;
        }

        return Rand.NextInt(0, 2) == 0 ? first : second;
    }

    internal bool IsTargetExcluded(ushort targetId, DateTime now)
    {
        return Volatile.Read(ref this._excludedTargets) is { IsEmpty: false } excluded
               && excluded.TryGetValue(targetId, out var untilUtc)
               && now < untilUtc;
    }

    internal int ExcludedTargetCount => Volatile.Read(ref this._excludedTargets)?.Count ?? 0;

    internal void RecordAttackAnswer(ushort targetId, bool isRealDamage)
    {
        if (this._noHitTargetId != targetId)
        {
            return;
        }

        if (isRealDamage)
        {
            this._noHitSinceUtc = DateTime.MinValue;
            this._lastAnswerSinceUtc = DateTime.MinValue;
        }
        else
        {
            // A miss proves the server is answering attacks on this target, so reset the 5 s
            // no-answer timer while keeping the 20 s miss-only timer ticking.
            this._lastAnswerSinceUtc = DateTime.MinValue;
        }
    }

    private void RecordAttackAttempt(ushort targetId, DateTime now)
    {
        if (this._noHitTargetId != targetId)
        {
            this._noHitTargetId = targetId;
            this._noHitSinceUtc = now;
            this._lastAnswerSinceUtc = now;
            this._lastAttackAttemptUtc = now;
            return;
        }

        if (this._lastAttackAttemptUtc != DateTime.MinValue
            && now - this._lastAttackAttemptUtc > AttackAttemptGapReset)
        {
            // Pause both timers when ExecuteAttackAsync has not run for > 3 s (stunned, buffing, walking, etc.).
            this._noHitSinceUtc = now;
            this._lastAnswerSinceUtc = now;
        }
        else
        {
            if (this._noHitSinceUtc == DateTime.MinValue)
            {
                this._noHitSinceUtc = now;
            }

            if (this._lastAnswerSinceUtc == DateTime.MinValue)
            {
                this._lastAnswerSinceUtc = now;
            }
        }

        this._lastAttackAttemptUtc = now;
    }

    private void CheckNoDamageHitTimeout(IAttackable target, DateTime now)
    {
        if (this._noHitTargetId != target.Id)
        {
            return;
        }

        var noAnswerTimedOut = this._lastAnswerSinceUtc != DateTime.MinValue
                               && now - this._lastAnswerSinceUtc >= this.ShortenForTestRun(NoAnswerTimeout);
        var missOnlyTimedOut = this._noHitSinceUtc != DateTime.MinValue
                               && now - this._noHitSinceUtc >= this.ShortenForTestRun(MissOnlyTimeout);

        if (noAnswerTimedOut || missOnlyTimedOut)
        {
            this.ExcludeTarget(target.Id, NoDamageHitExcludeDuration, now);
            if (ReferenceEquals(this._currentTarget, target))
            {
                this.ClearCurrentTargetAndNoHitState();
            }
            else
            {
                this.ResetNoHitState();
            }

            this._approachFailures = 0;
        }
    }

    private void ExcludeTarget(ushort targetId, TimeSpan duration, DateTime now)
    {
        var excluded = Volatile.Read(ref this._excludedTargets);
        if (excluded is null)
        {
            var created = new ConcurrentDictionary<ushort, DateTime>();
            excluded = Interlocked.CompareExchange(ref this._excludedTargets, created, null) ?? created;
        }

        excluded[targetId] = now + this.ShortenForTestRun(duration);
    }

    private void PruneExpiredExclusions(DateTime now)
    {
        if (Volatile.Read(ref this._excludedTargets) is not { IsEmpty: false } excluded)
        {
            return;
        }

        List<ushort>? expired = null;
        foreach (var pair in excluded)
        {
            if (now >= pair.Value)
            {
                expired ??= this._expiredExclusionScratch ??= new List<ushort>(4);
                expired.Add(pair.Key);
            }
        }

        if (expired is not null)
        {
            for (var i = 0; i < expired.Count; i++)
            {
                excluded.TryRemove(expired[i], out _);
            }

            expired.Clear();
        }
    }

    private void ResetNoHitState()
    {
        this._noHitTargetId = 0;
        this._noHitSinceUtc = DateTime.MinValue;
        this._lastAnswerSinceUtc = DateTime.MinValue;
        this._lastAttackAttemptUtc = DateTime.MinValue;
    }

    private void ClearCurrentTargetAndNoHitState()
    {
        if (this._currentTarget is { } current && this._noHitTargetId == current.Id)
        {
            this.ResetNoHitState();
        }

        this._currentTarget = null;
    }

    private bool IsEventRivalAttackable(Player target)
    {
        return !ReferenceEquals(target, this._player)
               && target.IsAlive
               && !target.IsAtSafezone()
               && !target.IsTeleporting
               && BotPvpRules.IsLegalPvpTarget(this._player, target);
    }

    private bool IsTargetInAttackRange(IAttackable target, byte range)
    {
        return target.IsInRange(this._player.Position, range);
    }

    private bool IsTargetStillValid(IAttackable target, DateTime now)
    {
        // A player target must stay legal for the whole fight: the self-defense window can expire
        // mid-fight (the player stopped hitting back and ran), and every further strike past that
        // point would be an unprovoked attack that escalates the bot's own hero state.
        if (target is Player playerTarget && !BotPvpRules.IsLegalPvpTarget(this._player, playerTarget))
        {
            return false;
        }

        return target.IsAlive
               && ReferenceEquals(target.CurrentMap, this._player.CurrentMap)
               && ReferenceEquals(this._player.CurrentMap?.GetObject(target.Id), target)
               && !target.IsAtSafezone()
               && !target.IsTeleporting
               && !this.IsTargetExcluded(target.Id, now)
               && (target.IsInRange(this.OriginPosition, this.HuntingRange)
                   || (target is Monster && target.IsInRange(this._player.Position, this.HuntingRange))
                   || ReferenceEquals(target, this.GetCounterAttackTarget()));
    }

    /// <summary>
    /// Gets the monster to fight back against with the long range counter attack: the monster which
    /// hit the player within the last few seconds, as long as it is a regular attackable monster and
    /// not too far away. The hunting range does not apply to it.
    /// </summary>
    private Monster? GetCounterAttackTarget()
    {
        if (this._config?.LongRangeCounterAttack != true
            || this._player.GetRecentMonsterAttacker(CounterAttackMemory) is not { } monster)
        {
            return null;
        }

        return ReferenceEquals(monster.CurrentMap, this._player.CurrentMap)
               && this.IsMonsterAttackable(monster)
               && monster.IsInRange(this._player.Position, this.HuntingRange * CounterAttackRangeFactor)
            ? monster
            : null;
    }

    private bool IsMonsterAttackable(Monster monster)
    {
        // A summoned monster (e.g. an elf's summon) is a Monster with a Monster definition, but it
        // belongs to a player: hitting it counts as an attack on the owner and grants self-defense against the bot.
        return monster.IsAlive
               && !monster.IsAtSafezone()
               && monster.SummonedBy is null
               && monster.Definition.ObjectKind == NpcObjectKind.Monster
               && Bots.BotFairnessRules.IsTargetAllowedForBot(this._player, monster.Definition, monster)
               && this.IsWithinSafeHuntLevel(monster);
    }

    /// <summary>
    /// With <see cref="IMuHelperSettings.OnlyHuntSafeMonsters"/> (server-side bots), the combat AI only
    /// engages monsters which pass the same <see cref="IsSafeTarget"/> check the bot navigator hunts by.
    /// Without this, a bot travelling through hostile territory picks a fight with any monster that
    /// comes within range - including ones far too strong - and dies. Human offline sessions keep the
    /// unrestricted behavior, since the player chose their hunting spot deliberately.
    /// </summary>
    private bool IsWithinSafeHuntLevel(Monster monster)
    {
        if (this._config?.OnlyHuntSafeMonsters != true)
        {
            return true;
        }

        if (this._player.CurrentMiniGame is not null)
        {
            // Inside a mini game event the opposition is not the bot's choice - it fights what
            // the event throws at it, like every other participant. Refusing "unsafe" waves
            // would leave the bot idling in the middle of a Blood Castle.
            return true;
        }

        if (this.IsBot && BotFairnessRules.IsAssistingHumanPartyMember(this._player))
        {
            // When assisting a human party member on their chosen map, relax the solo safe-level
            // cap so the party bot fights alongside the player instead of idling and only buffing.
            return true;
        }

        return IsSafeTarget(this._player, monster.Definition);
    }

    private static bool HasMoreThanThirtyPercentHealth(Monster monster)
    {
        if (monster.Attributes is not { } attrs)
        {
            return true;
        }

        var maxHp = attrs[Stats.MaximumHealth];
        return maxHp <= 0 || (attrs[Stats.CurrentHealth] / maxHp) > 0.30;
    }

    private async ValueTask ExecutePhysicalAttackAsync(IAttackable target)
    {
        var hitInfo = await target.AttackByAsync(this._player, null, false).ConfigureAwait(false);
        if (hitInfo is { } hit)
        {
            this.RecordAttackAnswer(target.Id, hit.TotalDamage > 0);
        }

        await this._player.ForEachWorldObserverAsync<IShowAnimationPlugIn>(
            p => p.ShowAnimationAsync(this._player, 120, target, this._player.Rotation),
            includeThis: true).ConfigureAwait(false);
    }

    private async ValueTask ExecuteAreaSkillAttackAsync(IAttackable target, SkillEntry skillEntry, bool isCombo)
    {
        var skill = skillEntry.Skill!;

        if (isCombo)
        {
            await this._player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(
                p => p.ShowComboAnimationAsync(this._player, target),
                includeThis: true).ConfigureAwait(false);
        }

        var rotationByte = AreaSkillTargetSelector.ConvertAngleToRotation((float)this._player.Position.GetAngleDegreeTo(target.Position));
        await this._player.ForEachWorldObserverAsync<IShowAreaSkillAnimationPlugIn>(
            p => p.ShowAreaSkillAnimationAsync(this._player, skill, target.Position, rotationByte),
            includeThis: true).ConfigureAwait(false);

        var monstersInRange = this._player.CurrentMap?
            .GetAttackablesInRange(target.Position, skill.Range)
            .OfType<Monster>()
            .Where(this.IsMonsterAttackable)
            ?? [];

        foreach (var monster in monstersInRange)
        {
            var hitInfo = await monster.AttackByAsync(this._player, skillEntry, isCombo).ConfigureAwait(false);
            if (hitInfo is { } hit)
            {
                this.RecordAttackAnswer(monster.Id, hit.TotalDamage > 0);
            }
        }

        // A player target is hit by the area skill as well. Outside of free-for-all events ONLY the
        // target itself (the self-defense aggressor): any bystanding player in the blast radius is
        // deliberately spared - a bot's self-defense must never splash uninvolved players, no
        // matter what it casts. Inside a mini game with free player killing (Chaos Castle) there
        // are no uninvolved players, so the skill splashes the other participants like any area
        // skill would. The legality re-check right at the strike closes the last race: the target
        // was legal when it was picked, but the situation may have changed in the meantime.
        IEnumerable<Player> playerTargets;
        if (this._player.CurrentMiniGame is { AllowPlayerKilling: true })
        {
            playerTargets = this._player.CurrentMap?
                    .GetAttackablesInRange(target.Position, skill.Range)
                    .OfType<Player>()
                    .Where(p => !ReferenceEquals(p, this._player))
                ?? [];
        }
        else
        {
            playerTargets = target is Player playerTarget ? [playerTarget] : [];
        }

        foreach (var player in playerTargets)
        {
            if (player.IsAlive && !player.IsAtSafezone()
                && BotPvpRules.IsLegalPvpTarget(this._player, player))
            {
                var hitInfo = await player.AttackByAsync(this._player, skillEntry, isCombo).ConfigureAwait(false);
                if (hitInfo is { } hit)
                {
                    this.RecordAttackAnswer(player.Id, hit.TotalDamage > 0);
                }
            }
        }
    }

    private async ValueTask ExecuteTargetedSkillAttackAsync(IAttackable target, Skill skill)
    {
        var strategy = this._player.GameContext.PlugInManager.GetStrategy<short, ITargetedSkillPlugin>(skill.Number)
            ?? DefaultPlugin;
        await strategy.PerformSkillAsync(this._player, target, (ushort)skill.Number).ConfigureAwait(false);
    }

    private SkillEntry? SelectAttackSkill()
    {
        if (this._config is null)
        {
            return null;
        }

        // If no skills are configured at all, don't attack - unless the AI is allowed to pick a skill
        // on its own (bots), in which case we fall through to the automatic selection below.
        if (this._config.BasicSkillId == 0
            && this._config.ActivationSkill1Id == 0
            && this._config.ActivationSkill2Id == 0
            && !this._config.AutoSelectBestSkill)
        {
            return null;
        }

        foreach (var slot in this._conditionalSkillSlots)
        {
            var skill = this.EvaluateConditionalSkill(slot);
            if (skill is not null && this.CanCastNow(skill))
            {
                return skill;
            }
        }

        if (this._config.BasicSkillId > 0)
        {
            var basicSkill = this._player.SkillList?.GetSkill((ushort)this._config.BasicSkillId);
            if (basicSkill is not null && this.CanCastNow(basicSkill))
            {
                return basicSkill;
            }
        }

        // No explicitly configured skill fired: let the AI pick the strongest affordable learned attack
        // skill. This scales with the character's level and mana pool, so higher-level bots naturally cast
        // stronger spells, and drop back to a basic attack (via FallbackBasicAttack) only when out of mana.
        if (this._config.AutoSelectBestSkill)
        {
            return this.SelectBestAffordableSkill();
        }

        return null;
    }

    /// <summary>
    /// Whether a cast would go through now: enough mana and ability, and the skill's delay has passed. A skill which is
    /// chosen although it still has to wait is refused silently, and the character would stand there without an attack.
    /// </summary>
    private bool CanCastNow(SkillEntry entry)
        => this._player.HasEnoughResources(entry)
           && !PlayerActions.Skills.RealmSkillCooldowns.IsCoolingDown(this._player, entry.Skill?.Number ?? 0, DateTime.UtcNow);

    /// <summary>
    /// Picks the strongest attack skill the character has learned and can currently afford (enough mana
    /// and ability). Only attack skills (direct hit or area damage) are considered; learned skills are
    /// always class-qualified, so this can never cast a skill the class is not entitled to.
    /// </summary>
    private SkillEntry? SelectBestAffordableSkill()
    {
        if (this._tickBestSkillComputed)
        {
            // Computed once per tick: both the attack-range check and the attack itself need it.
            return this._tickBestSkill;
        }

        this._tickBestSkillComputed = true;
        if (this._player.SkillList is not { } skillList)
        {
            return null;
        }

        var ridesFenrir = this.RidesFenrir();
        var isBot = this.IsBot;
        var candidates = new List<(SkillEntry Entry, float Score)>();
        foreach (var entry in skillList.Skills)
        {
            if (entry.Skill is not { } skill
                || !BotProgression.IsAttackSkill(skill)
                || BotProgression.IsCastleSiegeOnly(skill)
                || (BotProgression.RequiresPet(skill) && !ridesFenrir)

                // Mount-bound skills are never selectable for bots - no mount detection needed, even if
                // a looted pet sits in the pet slot. This also covers bots which had already learned
                // such a skill before the gate existed. Humans keep their mounted skills: their client
                // only enables the cast while riding anyway.
                || (isBot && BotProgression.RequiresMount(skill))
                || skill.Range == 0

                // Same trap as the buffs: a character keeps its skills across a reset but not the level
                // which unlocked them, and the cast is refused deep inside, silently. A single-target
                // skill picked here would simply not go off - the basic attack only steps in when NO
                // skill was selected, not when the selected one fails.
                || !BotProgression.MeetsRequirements(skill, attribute => this._player.Attributes?[attribute])
                || !this.CanCastNow(entry))
            {
                continue;
            }

            candidates.Add((entry, this.ScoreSkill(skill)));
        }

        if (candidates.Count == 0)
        {
            this._tickBestSkill = null;
            return null;
        }

        // Among skills which are worth about the same, reach decides. The flat bonus of a skill is added
        // to the character's own damage, so at a few thousand base damage the gap between the strongest
        // spell and the second strongest is a rounding error - while three tiles of range are three tiles
        // whether the character is level 20 or 400. This is what stopped every wizard from fighting at
        // arm's length with Hellfire.
        var bestScore = candidates.Max(c => c.Score);
        return this._tickBestSkill = candidates
            .Where(c => c.Score >= bestScore * EquivalentSkillScoreShare)
            .OrderByDescending(c => c.Entry.Skill!.Range)
            .ThenByDescending(c => c.Entry.Skill!.MasterDefinition is not null)
            .ThenByDescending(c => c.Score)
            .First()
            .Entry;
    }

    /// <summary>
    /// Estimates what one cast of the skill is worth right now: the damage of a single hit, times the
    /// number of hits the skill performs, times the number of monsters an area skill would catch.
    /// <see cref="Skill.AttackDamage"/> alone does not say it - it is a flat bonus added to the
    /// character's base damage, so a skill can carry none at all and still be the strongest thing the
    /// class owns, which is exactly the case for a Rage Fighter's four-hit skills.
    /// </summary>
    private float ScoreSkill(Skill skill)
    {
        var attributes = this._player.Attributes;
        var baseDamage = skill.DamageType switch
        {
            DamageType.Wizardry => attributes?[Stats.MaximumWizBaseDmg] ?? 0,
            DamageType.Curse => attributes?[Stats.MaximumCurseBaseDmg] ?? 0,

            // Only reached when the character actually rides a Fenrir - the skill is filtered out
            // otherwise, because this attribute is derived from the character's own stats and says
            // nothing about whether the pet is there (see RidesFenrir).
            DamageType.Fenrir => attributes?[Stats.FenrirBaseDmg] ?? 0,
            _ => attributes?[Stats.MaximumPhysBaseDmg] ?? 0,
        };

        var perHit = baseDamage + skill.AttackDamage;
        var hits = Math.Max((int)skill.NumberOfHitsPerAttack, 1);
        var targets = BotProgression.IsAreaSkill(skill)
            ? Math.Clamp(this._targetsAroundCurrent, 1, MaxScoredAreaTargets)
            : 1;

        return perHit * hits * targets;
    }

    /// <summary>
    /// Determines whether the character actually rides a Fenrir, which the skills reported by
    /// <see cref="BotProgression.RequiresPet"/> need in order to be worth anything.
    /// </summary>
    private bool RidesFenrir()
        => this._player.Inventory?.GetItem(InventoryConstants.PetSlot) is
        {
            Durability: > 0.0,
            Definition: { Group: FenrirItemGroup, Number: FenrirItemNumber },
        };

    /// <summary>
    /// Evaluates whether the skill in the given slot should fire this tick.
    /// </summary>
    private SkillEntry? EvaluateConditionalSkill(ConditionalSkillSlot slot)
    {
        if (slot.SkillId <= 0)
        {
            return null;
        }

        if (slot.UseTimer && !slot.UseCondition)
        {
            if (slot.TimerIntervalSeconds <= 0)
            {
                return null;
            }

            var secondsSinceLastUse = (DateTime.UtcNow - slot.LastUseTime).TotalSeconds;
            if (secondsSinceLastUse >= this.ShortenForTestRun(TimeSpan.FromSeconds(slot.TimerIntervalSeconds)).TotalSeconds)
            {
                slot.LastUseTime = DateTime.UtcNow;
                return this._player.SkillList?.GetSkill((ushort)slot.SkillId);
            }

            return null;
        }

        if (slot.UseCondition && !slot.UseTimer)
        {
            int threshold = slot.SubCondition switch
            {
                0 => 2,
                1 => 3,
                2 => 4,
                3 => 5,
                _ => int.MaxValue,
            };

            int monsterCount = slot.ConditionAttacking
                ? this.CountMonstersAttackingPlayer()
                : this._nearbyMonsterCount;

            if (monsterCount >= threshold)
            {
                return this._player.SkillList?.GetSkill((ushort)slot.SkillId);
            }
        }

        return null;
    }

    private int CountMonstersAttackingPlayer()
    {
        return this.GetAttackableMonstersInHuntingRange()
            .Count(m => m.IsTargetingPlayer(this._player));
    }

    private async ValueTask ExecuteComboAttackAsync()
    {
        if (this._currentTarget is null)
        {
            this._currentComboStep = 0;
            return;
        }

        var ids = this.GetConfiguredComboSkillIds();
        if (ids.Count < MinComboSkillCount)
        {
            await this.ExecuteAttackAsync(this._currentTarget).ConfigureAwait(false);
            return;
        }

        var skillId = (ushort)ids[this._currentComboStep % ids.Count];
        var skillEntry = this._player.SkillList?.GetSkill(skillId);

        if (skillEntry?.Skill is { } currentSkill && !this._currentTarget.IsInRange(this._player.Position, (byte)currentSkill.Range + 1))
        {
            this._currentComboStep = 0;
            return;
        }

        bool isAreaSkill = skillEntry?.Skill?.SkillType is SkillType.AreaSkillAutomaticHits or SkillType.AreaSkillExplicitTarget or SkillType.AreaSkillExplicitHits;
        var comboState = this._player.ComboState;
        var stateBefore = comboState?.CurrentState;

        if (isAreaSkill)
        {
            bool isActuallyCombo = false;
            if (skillEntry?.Skill is { } skill && comboState is not null)
            {
                isActuallyCombo = await comboState.RegisterSkillAsync(skill).ConfigureAwait(false);
            }

            await this.ExecuteAttackAsync(this._currentTarget, skillEntry, isActuallyCombo).ConfigureAwait(false);

            if (isActuallyCombo)
            {
                this._skillCooldownTicks = ComboFinisherDelayTicks;
                this._currentComboStep = 0;
            }
            else
            {
                this._skillCooldownTicks = InterSkillDelayTicks;
                this._currentComboStep++;
            }
        }
        else
        {
            await this.ExecuteAttackAsync(this._currentTarget, skillEntry, false).ConfigureAwait(false);

            var stateAfter = comboState?.CurrentState;
            if (stateBefore != comboState?.InitialState && stateAfter == comboState?.InitialState)
            {
                this._skillCooldownTicks = ComboFinisherDelayTicks;
                this._currentComboStep = 0;
            }
            else
            {
                this._skillCooldownTicks = InterSkillDelayTicks;
                this._currentComboStep++;
            }
        }
    }

    private List<int> GetConfiguredComboSkillIds()
    {
        var ids = new List<int>();
        if (this._config is not null)
        {
            if (this._config.BasicSkillId > 0)
            {
                ids.Add(this._config.BasicSkillId);
            }

            if (this._config.ActivationSkill1Id > 0)
            {
                ids.Add(this._config.ActivationSkill1Id);
            }

            if (this._config.ActivationSkill2Id > 0)
            {
                ids.Add(this._config.ActivationSkill2Id);
            }
        }

        var rules = PlugIns.GameplayRules.PlayerRulesPlugIn.For(this._player.GameContext);
        ids.RemoveAll(id => this._player.SkillList?.GetSkill((ushort)id)?.Skill is { } skill && rules.IsOff(skill));
        return ids;
    }

    /// <summary>A bot of a fast test run waits shorter, as it walks and strikes faster; everybody else waits the normal time.</summary>
    private TimeSpan ShortenForTestRun(TimeSpan normal) => Bots.TestRuns.BotTestClock.Shorten(normal, Bots.TestRuns.BotTestWorld.GetSpeed(this._player));

    private byte GetEffectiveAttackRange()
    {
        if (this._config is null)
        {
            return DefaultRange;
        }

        var skillIds = this._config.UseCombo
            ? this.GetConfiguredComboSkillIds()
            : (this._config.BasicSkillId > 0 ? [this._config.BasicSkillId] : []);

        if (skillIds.Count > 0)
        {
            var ranges = skillIds
                .Select(id => this._player.SkillList?.GetSkill((ushort)id)?.Skill?.Range ?? 0)
                .Where(r => r > 0)
                .ToList();

            if (ranges.Count > 0)
            {
                return (byte)ranges.Min();
            }
        }

        // Bots have no configured skill IDs but auto-select their attack skill; use the range of the skill
        // they would actually cast now, so ranged casters attack from a distance instead of closing to melee.
        if (this._config.AutoSelectBestSkill
            && this.SelectBestAffordableSkill()?.Skill?.Range is { } autoRange
            && autoRange > 0)
        {
            return (byte)autoRange;
        }

        if (this._player.Attributes is { } attributes
            && (attributes[Stats.IsBowEquipped] > 0 || attributes[Stats.IsCrossBowEquipped] > 0))
        {
            return BowRange;
        }

        return DefaultRange;
    }

    private SkillEntry? FindDrainLifeSkill()
    {
        return this._player.SkillList?.Skills.FirstOrDefault(s =>
            s.Skill is { Number: DrainLifeBaseSkillId or DrainLifeStrengthenerSkillId or DrainLifeMasterySkillId });
    }

    /// <summary>
    /// Holds the configuration for one conditional skill slot, along with its mutable last-use timestamp.
    /// </summary>
    private sealed class ConditionalSkillSlot(int skillId, bool useTimer, int timerIntervalSeconds, bool useCondition, bool conditionAttacking, int subCondition)
    {
        public int SkillId { get; } = skillId;
        public bool UseTimer { get; } = useTimer;
        public int TimerIntervalSeconds { get; } = timerIntervalSeconds;
        public bool UseCondition { get; } = useCondition;
        public bool ConditionAttacking { get; } = conditionAttacking;
        public int SubCondition { get; } = subCondition;
        public DateTime LastUseTime { get; set; }
    }
}