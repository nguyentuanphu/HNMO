// <copyright file="CombatHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets a character without a client fight.</summary>
/// <remarks>
/// Unconfirmed: it hunts around the place where it began, keeps its target as long as possible, and then
/// takes the nearest one; to a target without a way it only comes back after some seconds; the second skill comes before the third one, and
/// both before the first; the first use of a skill with a time doesn't wait; without a usable skill, it only hits if
/// <see cref="IMuHelperSettings.FallbackBasicAttack"/> is set.
/// </remarks>
public sealed class CombatHandler
{
    private const byte DefaultRange = 1;
    private const byte BowRange = 6;
    private const int CrowdRange = 3;
    private const int ComboLength = 3;
    private const int InterSkillDelayTicks = 1;
    private const int ComboFinisherDelayTicks = 3;
    private const int FewestMonsters = 2;
    private const byte HitAnimation = 120;
    private const short DrainLife = 214;

    private const int MaximumFailedApproaches = 3;
    private const int MeleeThreatRange = 2;
    private const int FarTargetDistance = 5;
    private const int MeleeMonsterAttackRange = 2;
    private const double FinishTargetHealthPercent = 30.0;

    private static readonly TimeSpan AvoidTime = TimeSpan.FromSeconds(10);

    private readonly OfflinePlayer _player;
    private readonly IMuHelperSettings? _config;
    private readonly MovementHandler _movement;
    private readonly TargetedSkillAction _targetedAction = new();
    private readonly AreaSkillAttackAction _areaAction = new();
    private readonly HitAction _hitAction = new();
    private readonly Dictionary<IAttackable, DateTime> _avoided = [];
    private readonly IReadOnlyList<ConditionalSkill> _conditionalSkills;
    private Monster? _target;
    private int _comboStep;
    private (IAttackable? Target, int Count) _failedApproaches;

    /// <summary>Initializes a new instance of the <see cref="CombatHandler"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="config">The settings.</param>
    /// <param name="movementHandler">Lets the player walk.</param>
    public CombatHandler(OfflinePlayer player, IMuHelperSettings? config, MovementHandler movementHandler)
    {
        this._player = player;
        this._config = config;
        this._movement = movementHandler;
        this.HuntingRange = CalculateHuntingRange(config);
        this._conditionalSkills = config is null
            ? []
            : [
                new(config.ActivationSkill1Id, config.Skill1UseTimer, config.DelayMinSkill1, config.Skill1UseCondition, config.Skill1ConditionAttacking, config.Skill1SubCondition),
                new(config.ActivationSkill2Id, config.Skill2UseTimer, config.DelayMinSkill2, config.Skill2UseCondition, config.Skill2ConditionAttacking, config.Skill2SubCondition),
            ];
    }

    /// <summary>Gets how many steps it waits before the next attack.</summary>
    public int SkillCooldownTicks { get; private set; }

    /// <summary>Gets how many tiles away it hunts.</summary>
    public byte HuntingRange { get; }

    private DateTime Now => this._player.GameContext.Clock.UtcNow;

    /// <summary>Gets how many tiles away a character hunts. It's at least one.</summary>
    /// <param name="config">The settings.</param>
    /// <returns>The number of tiles.</returns>
    public static byte CalculateHuntingRange(IMuHelperSettings? config) => (byte)Math.Clamp(config?.HuntingRange ?? DefaultRange, DefaultRange, byte.MaxValue);

    /// <summary>Determines whether a character can hunt a kind of monster without a great risk, and in a reasonable time.</summary>
    /// <param name="player">The player.</param>
    /// <param name="monster">The kind of monster.</param>
    /// <returns><c>true</c>, if it can.</returns>
    public static bool IsSafeTarget(Player player, MonsterDefinition monster) => TargetSafety.IsSafe(player, monster);

    /// <summary>Counts one step.</summary>
    public void DecrementCooldown() => this.SkillCooldownTicks = Math.Max(0, this.SkillCooldownTicks - 1);

    /// <summary>Attacks a monster, or goes towards it.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PerformAttackAsync()
    {
        if (this._config is not { } config || this.SkillCooldownTicks > 0 || !SkillUse.CanAct(this._player))
        {
            return;
        }

        if (config.UseSelfDefense && this._player.Opponent is { } opponent && !this.IsAvoided(opponent) && SkillUse.CanAttack(this._player, opponent, byte.MaxValue))
        {
            await this.StrikeBackAsync(opponent).ConfigureAwait(false);
            return;
        }

        if (this._player.Objective is { } objective && !this.IsAvoided(objective) && SkillUse.CanAttack(this._player, objective, byte.MaxValue))
        {
            await this.StrikeBackAsync(objective).ConfigureAwait(false);
            return;
        }

        var humanLeader = config.SupportParty && this._player is BotPlayer ? OfflineParty.GetHumanPartyLeaderInRange(this._player) : null;
        if (humanLeader is not null && this._player is BotPlayer bot)
        {
            bot.MoveHuntingOrigin(humanLeader.Position);
        }

        if (this.FindTarget(config, humanLeader) is not { } target)
        {
            return;
        }

        if (!await this.IsReachedAsync(target, this.GetAttackRange(config)).ConfigureAwait(false))
        {
            return;
        }

        this._player.Rotation = this._player.Position.GetDirectionTo(target.Position);
        if (this.GetCombo(config) is { Count: ComboLength } combo)
        {
            if (await this.TryUseAsync(target, combo[this._comboStep]).ConfigureAwait(false))
            {
                this.CountComboStep();
                return;
            }
        }
        else
        {
            foreach (var skill in this._conditionalSkills)
            {
                if (this.FindUsable(target, skill.Id) is { } entry && skill.IsDue(this.Now, this.CountMonsters))
                {
                    await this.UseAsync(target, entry).ConfigureAwait(false);
                    return;
                }
            }

            if (await this.TryUseAsync(target, config.BasicSkillId).ConfigureAwait(false))
            {
                return;
            }
        }

        if (config.AutoSelectBestSkill && this.SelectBestSkill() is { } best && this.IsInRange(target, best.Skill!))
        {
            await this.UseAsync(target, best).ConfigureAwait(false);
        }
        else if (config.FallbackBasicAttack && await this.IsReachedAsync(target, this.GetWeaponRange()).ConfigureAwait(false))
        {
            await this._hitAction.HitAsync(this._player, target, HitAnimation, this._player.Rotation).ConfigureAwait(false);
        }
    }

    /// <summary>Takes life from a monster if the character needs it. As before, the health for the healing counts, and the usual attack follows in the same step.</summary>
    /// <returns>The task.</returns>
    public async ValueTask PerformDrainLifeRecoveryAsync()
    {
        if (this._config is { UseDrainLife: true } config
            && this._player.Attributes is { } attributes
            && attributes[Stats.CurrentHealth] * 100 / Math.Max(1, attributes[Stats.MaximumHealth]) < config.HealThresholdPercent
            && BestSkill.Find(this._player, DrainLife) is { } skill
            && this.FindTarget(config) is { } target)
        {
            await this.TryUseAsync(target, skill.Skill!.Number).ConfigureAwait(false);
        }
    }

    private static bool IsAboveHealthPercent(Monster monster, double percent)
    {
        var maximumHealth = monster.Attributes[Stats.MaximumHealth];
        return maximumHealth > 0f && (double)monster.CurrentHealth * 100.0 > (double)maximumHealth * percent;
    }

    private Monster? FindTarget(IMuHelperSettings config, Player? humanLeader = null)
    {
        if (humanLeader?.RecentAttackTarget is Monster leaderTarget && this.CanBeTarget(leaderTarget, config, humanLeader))
        {
            this._target = leaderTarget;
            return leaderTarget;
        }

        if (this._target is { } known && this.CanBeTarget(known, config, humanLeader))
        {
            if (MovementHandler.GetDistance(this._player.Position, known.Position) >= FarTargetDistance
                && IsAboveHealthPercent(known, FinishTargetHealthPercent)
                && this.FindNearbyMeleeThreat(config, known, humanLeader) is { } threat)
            {
                this._target = threat;
                return threat;
            }

            return known;
        }

        this._target = this._player.CurrentMap?.GetAttackablesInRange(this._player.Position, byte.MaxValue)
            .OfType<Monster>()
            .Where(x => this.CanBeTarget(x, config, humanLeader))
            .MinBy(x => MovementHandler.GetDistance(this._player.Position, x.Position));
        return this._target;
    }

    private Monster? FindNearbyMeleeThreat(IMuHelperSettings config, Monster currentTarget, Player? humanLeader = null)
        => this._player.CurrentMap?.GetAttackablesInRange(this._player.Position, MeleeThreatRange + 1)
            .OfType<Monster>()
            .Where(x => x != currentTarget
                && x.Definition.AttackRange <= MeleeMonsterAttackRange
                && MovementHandler.GetDistance(this._player.Position, x.Position) <= MeleeThreatRange
                && this.CanBeTarget(x, config, humanLeader))
            .MinBy(x => MovementHandler.GetDistance(this._player.Position, x.Position));

    private bool CanBeTarget(Monster monster, IMuHelperSettings config, Player? humanLeader = null)
        => this.IsMonster(monster)
            && (this.IsInHuntingRange(monster) || this.IsCounterAttack(monster, config))
            && !this.IsAvoided(monster)
            && (!config.OnlyHuntSafeMonsters
                || this._player.CurrentMiniGame is not null
                || (humanLeader is not null && BotFairnessRules.IsTargetAllowedForBot(this._player, monster.Definition, monster))
                || IsSafeTarget(this._player, monster.Definition));

    private bool IsAvoided(IAttackable target) => this._avoided.TryGetValue(target, out var end) && this.Now < end;

    /// <summary>Attacks a player, or what has to be destroyed. Skills which could hit others as well aren't used.</summary>
    private async ValueTask StrikeBackAsync(IAttackable opponent)
    {
        var skill = BestSkill.Select(this._player, 1, true);
        if (await this.IsReachedAsync(opponent, skill?.Skill!.Range is > 0 and var range ? (byte)range : this.GetWeaponRange()).ConfigureAwait(false))
        {
            this._player.Rotation = this._player.Position.GetDirectionTo(opponent.Position);
            await (skill is null ? this._hitAction.HitAsync(this._player, opponent, HitAnimation, this._player.Rotation) : this.UseAsync(opponent, skill)).ConfigureAwait(false);
        }
    }

    private bool IsMonster(Monster monster)
        => monster is { Kind: CombatantKind.Monster, Definition.ObjectKind: NpcObjectKind.Monster } && SkillUse.CanAttack(this._player, monster, byte.MaxValue);

    private bool IsInHuntingRange(Monster monster) => MovementHandler.GetDistance(this._player.HuntingOrigin, monster.Position) <= this.HuntingRange;

    /// <summary>Determines whether a monster attacks from outside the place where the character hunts, and it's set to strike back.</summary>
    private bool IsCounterAttack(Monster monster, IMuHelperSettings config) => config.LongRangeCounterAttack && this._player.WasHitBy(monster);

    private int CountMonsters(bool onlyAttacking)
        => this._player.CurrentMap?.GetAttackablesInRange(this._player.Position, byte.MaxValue).OfType<Monster>()
            .Count(x => this.IsMonster(x) && this.IsInHuntingRange(x) && (!onlyAttacking || x.Target == this._player)) ?? 0;

    /// <summary>Goes towards the target if it isn't in reach.</summary>
    private async ValueTask<bool> IsReachedAsync(IAttackable target, byte range)
    {
        if (MovementHandler.GetDistance(this._player.Position, target.Position) <= range)
        {
            this._failedApproaches = default;
            return true;
        }

        if (await this._movement.MoveCloserToTargetAsync(target, range, target is not Monster monster || !this.IsInHuntingRange(monster)).ConfigureAwait(false))
        {
            this._failedApproaches = default;
            return false;
        }

        this._failedApproaches = (target, this._failedApproaches.Target == target ? this._failedApproaches.Count + 1 : 1);
        if (this._failedApproaches.Count >= MaximumFailedApproaches)
        {
            this._failedApproaches = default;
            foreach (var old in this._avoided.Where(x => x.Value <= this.Now).Select(x => x.Key).ToList())
            {
                this._avoided.Remove(old);
            }

            this._avoided[target] = this.Now + AvoidTime;
            this._target = null;
        }

        return false;
    }

    private byte GetAttackRange(IMuHelperSettings config)
    {
        int[] chosen = config.UseCombo ? [config.BasicSkillId, config.ActivationSkill1Id, config.ActivationSkill2Id] : [config.BasicSkillId];
        var ranges = chosen.Where(x => x > 0).Select(x => (int)(this._player.SkillList?.GetSkill((ushort)x)?.Skill!.Range ?? 0)).Where(x => x > 0).ToList();
        var range = ranges.Count > 0 ? ranges.Min() : config.AutoSelectBestSkill ? this.SelectBestSkill()?.Skill!.Range ?? 0 : 0;
        return range > 0 ? (byte)Math.Min(byte.MaxValue, range) : this.GetWeaponRange();
    }

    private bool IsInRange(IAttackable target, Skill skill) => MovementHandler.GetDistance(this._player.Position, target.Position) <= Math.Max(DefaultRange, skill.Range);

    private byte GetWeaponRange()
        => this._player.Attributes is { } attributes && (attributes[Stats.IsBowEquipped] > 0 || attributes[Stats.IsCrossBowEquipped] > 0) ? BowRange : DefaultRange;

    private SkillEntry? SelectBestSkill()
        => BestSkill.Select(
            this._player,
            this._target is { } target ? this._player.CurrentMap?.GetAttackablesInRange(target.Position, 2 * CrowdRange).OfType<Monster>().Count(x => this.IsMonster(x) && MovementHandler.GetDistance(target.Position, x.Position) <= CrowdRange) ?? 0 : 0);

    private List<int>? GetCombo(IMuHelperSettings config)
        => config.UseCombo
            ? [.. new[] { config.BasicSkillId, config.ActivationSkill1Id, config.ActivationSkill2Id }.Where(x => x > 0)]
            : null;

    /// <remarks>A character which can't do combos uses the three skills one after the other as well, but without the break after them.</remarks>
    private void CountComboStep()
    {
        var isPossible = this._player.SelectedCharacter?.CharacterClass?.ComboDefinition is not null && this._player.Attributes![Stats.IsSkillComboAvailable] > 0;
        var isOver = isPossible ? this._player.ComboStage == ComboStage.Initial : this._comboStep == ComboLength - 1;
        this._comboStep = isOver ? 0 : (this._comboStep + 1) % ComboLength;
        this.SkillCooldownTicks = isOver && isPossible ? ComboFinisherDelayTicks : InterSkillDelayTicks;
    }

    private SkillEntry? FindUsable(IAttackable target, int id)
        => id > 0
            && this._player.SkillList?.GetSkill((ushort)id) is { Skill: { } skill } entry
            && BestSkill.IsAttack(skill)
            && this.IsInRange(target, skill)
            && SkillUse.CanUse(this._player, skill) ? entry : null;

    private async ValueTask<bool> TryUseAsync(IAttackable target, int id)
    {
        if (this.FindUsable(target, id) is not { } entry)
        {
            return false;
        }

        await this.UseAsync(target, entry).ConfigureAwait(false);
        return true;
    }

    private ValueTask UseAsync(IAttackable target, SkillEntry entry)
    {
        var skill = entry.Skill!;
        if (!BestSkill.IsArea(skill))
        {
            return this._targetedAction.PerformSkillAsync(this._player, target, (ushort)skill.Number);
        }

        // What isn't aimed at a place goes out from the player.
        var center = skill.AreaSkillSettings is { UseTargetAreaFilter: true } || skill.ImplicitTargetRange > 0 ? target.Position : this._player.Position;
        return this._areaAction.AttackAsync(this._player, target.Id, (ushort)skill.Number, center, FrustumBasedTargetFilter.GetRotation(this._player.Position, target.Position), true);
    }

    /// <summary>The second or third skill, which is only used after a time or if enough monsters are there. As before, it's never used if both is set.</summary>
    private sealed class ConditionalSkill(int id, bool hasTimer, int seconds, bool hasCondition, bool onlyAttacking, int subCondition)
    {
        private DateTime _lastUse = DateTime.MinValue;

        public int Id => id;

        public bool IsDue(DateTime now, Func<bool, int> countMonsters)
        {
            if (hasTimer == hasCondition)
            {
                return false;
            }

            if (hasCondition)
            {
                return countMonsters(onlyAttacking) >= subCondition + FewestMonsters;
            }

            if (seconds <= 0 || (now - this._lastUse).TotalSeconds < seconds)
            {
                return false;
            }

            this._lastUse = now;
            return true;
        }
    }
}
