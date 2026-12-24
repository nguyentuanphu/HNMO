// <copyright file="CrywolfMonsterIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>A monster of the army. It fights against players whom it can reach, and otherwise goes where the army goes.</summary>
/// <param name="monster">The monster.</param>
/// <param name="settings">The settings.</param>
/// <param name="getStage">Gets what the army does.</param>
/// <param name="getDestination">Gets the place to which the monster wants to go; <c>null</c> if it stands still.</param>
/// <remarks>Unconfirmed: half of an odd number is rounded down.</remarks>
public class CrywolfMonsterIntelligence(Monster monster, CrywolfEventDefinition settings, Func<CrywolfArmyStage> getStage, Func<Monster, Point?> getDestination)
    : BasicMonsterIntelligence(monster)
{
    private const short DefenseEffect = 2;
    private readonly List<CrywolfMonsterSkill> _skills = [.. settings.MonsterSkills.Where(x => x.MonsterNumber == monster.Definition.Number)];
    private volatile IAttackable? _lastAttacker;

    /// <summary>Gets the settings.</summary>
    protected CrywolfEventDefinition Settings => settings;

    /// <inheritdoc />
    protected override bool WalksInSafezone => true;

    /// <inheritdoc />
    public override async ValueTask<TimeSpan> ActAsync()
    {
        var definition = this.Monster.Definition;
        if (getStage() == CrywolfArmyStage.Wait || !this.Monster.CanAttack)
        {
            return definition.MoveDelay;
        }

        if (this.SelectTarget() is { } target)
        {
            await this.AttackAsync(target).ConfigureAwait(false);
            return definition.AttackDelay;
        }

        return getDestination(this.Monster) is { } place
            ? await this.StepTowardsAsync(CrywolfWayPoints.GetNext(this.Monster.Position, place), true).ConfigureAwait(false)
            : definition.MoveDelay;
    }

    /// <inheritdoc />
    public override void RegisterHit(ICombatant attacker)
    {
        if (attacker is IAttackable { Kind: CombatantKind.Player } target)
        {
            this._lastAttacker = target;
        }
    }

    /// <inheritdoc />
    public override void Forget() => this._lastAttacker = null;

    /// <inheritdoc />
    protected override async ValueTask AttackAsync(IAttackable target)
    {
        var random = this.Monster.Random;
        if (this._skills.Count == 0 || !random.NextPercent(settings.SkillChance))
        {
            await base.AttackAsync(target).ConfigureAwait(false);
            return;
        }

        var skill = this._skills[random.NextInt(0, this._skills.Count)];
        this.Monster.TurnTo(target);
        await this.Monster.CurrentMap.NotifyAsync(
            this.Monster,
            x => x.ShowAsync<ICrywolfEventViewPlugIn>(view => view.ShowMonsterSkillAsync(this.Monster, target, skill.SkillNumber))).ConfigureAwait(false);
        foreach (var victim in this.GetVictims(skill, target))
        {
            await this.Monster.HitWithoutSkillAsync(victim).ConfigureAwait(false);
            if (victim is Player player)
            {
                await player.RunLoggedAsync(() => this.ApplyAsync(skill, player)).ConfigureAwait(false);
            }
        }
    }

    private IAttackable? SelectTarget()
    {
        var range = this.Monster.Definition.AttackRange;
        return this._lastAttacker is { } attacker && this.CanReach(attacker)
            ? attacker
            : this.Monster.CurrentMap.GetAttackablesInRange(this.Monster.Position, range + 1)
                .Where(this.CanReach)
                .MinBy(x => this.Monster.Position.EuclideanDistanceSquaredTo(x.Position));
    }

    private bool CanReach(IAttackable target)
        => target.Kind == CombatantKind.Player
            && this.CanBeTarget(target, this.Monster.Definition.AttackRange)
            && this.Monster.CurrentMap.Terrain.HasLineOfSight(this.Monster.Position, target.Position);

    private List<IAttackable> GetVictims(CrywolfMonsterSkill skill, IAttackable target)
        => skill.Radius <= 0
            ? [target]
            : [.. this.Monster.CurrentMap.GetAttackablesInRange(this.Monster.Position, skill.Radius + 1)
                .Where(x => x is { Kind: CombatantKind.Player, IsAlive: true, IsTeleporting: false, IsInSafezone: false } && NpcAttack.IsInRange(this.Monster.Position, x.Position, skill.Radius))];

    private async ValueTask ApplyAsync(CrywolfMonsterSkill skill, Player player)
    {
        var random = this.Monster.Random;
        if (this.IsStillThere(player) && random.NextPercent(skill.PushChance))
        {
            var place = SkillPush.GetPosition(this.Monster.Position, player.Position, settings.PushDistance, this.Monster.CurrentMap.Terrain, random);
            if (place != player.Position)
            {
                await player.MoveAsync(place).ConfigureAwait(false);
            }
        }

        if (this.IsStillThere(player) && random.NextPercent(skill.StunChance))
        {
            await this.StunAsync(player).ConfigureAwait(false);
        }

        if (this.IsStillThere(player) && random.NextPercent(skill.RemoveDefenseChance))
        {
            await player.MagicEffectList.RemoveEffectAsync(DefenseEffect).ConfigureAwait(false);
        }

        foreach (var (attribute, chance) in new[] { (Stats.CurrentMana, skill.HalveManaChance), (Stats.CurrentAbility, skill.HalveAbilityChance) })
        {
            if (this.IsStillThere(player) && random.NextPercent(chance))
            {
                player.Halve(attribute);
            }
        }
    }

    private bool IsStillThere(Player player) => player.IsAlive && player.CurrentMap == this.Monster.CurrentMap;

    private async ValueTask StunAsync(Player player)
    {
        if (player.GameContext.Configuration.MagicEffects.FirstOrDefault(x => x.Number == CrywolfArmy.StunEffect) is { } effect)
        {
            await player.MagicEffectList.AddEffectAsync(new MagicEffect(effect, settings.StunDuration, [new(Stats.IsStunned, new ConstantElement(1))])).ConfigureAwait(false);
        }
    }
}
