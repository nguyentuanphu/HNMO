// <copyright file="ImperialGuardianIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>The behaviour of the monsters of the Imperial Guardian: that of all monsters, but now and then they use a skill, and some can get furious.</summary>
/// <remarks>A monster gets furious at its next turn, and not at the hit. A player whom the attack of the skill misses can be stunned, too.</remarks>
/// <param name="monster">The monster.</param>
/// <param name="settings">The settings.</param>
public class ImperialGuardianIntelligence(Monster monster, ImperialGuardianEventDefinition settings) : BasicMonsterIntelligence(monster)
{
    /// <summary>The number of the effect of those who are stunned. Without it nobody is stunned.</summary>
    public const short StunEffectNumber = 61;

    private readonly IReadOnlyList<ImperialGuardianMonsterSkill> _skills = [.. settings.MonsterSkills.Where(x => x.MonsterNumber == monster.Definition.Number)];

    /// <summary>Gets a value indicating whether the monster is furious. It stays so.</summary>
    public bool IsFurious { get; private set; }

    /// <inheritdoc />
    protected override bool SleepsWithoutObservers => false;

    /// <inheritdoc />
    public override async ValueTask<TimeSpan> ActAsync()
    {
        await this.CheckRageAsync().ConfigureAwait(false);
        return await base.ActAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask AttackAsync(IAttackable target)
    {
        if (this._skills.Count == 0 || settings.SkillChance <= 0 || !this.Monster.Random.NextRandomBool(settings.SkillChance))
        {
            await base.AttackAsync(target).ConfigureAwait(false);
            return;
        }

        var skill = this._skills[this.Monster.Random.NextInt(0, this._skills.Count)];
        this.Monster.TurnTo(target);
        await this.ShowAsync(target, skill.SkillNumber).ConfigureAwait(false);
        foreach (var victim in this.GetVictims(skill, target))
        {
            await this.Monster.HitAsync(victim).ConfigureAwait(false);
            if (victim is Player { IsAlive: true } player && skill.StunChance > 0 && this.Monster.Random.NextRandomBool(skill.StunChance))
            {
                await StunAsync(player, skill.StunDuration).ConfigureAwait(false);
            }
        }
    }

    private static ValueTask StunAsync(Player player, TimeSpan duration)
        => player.GameContext.Configuration.MagicEffects.FirstOrDefault(x => x.Number == StunEffectNumber) is { } effect && player.MagicEffectList is { } effects
            ? effects.AddEffectAsync(new MagicEffect(effect, duration, [new(Stats.IsStunned, new ConstantElement(1))]))
            : default;

    private IReadOnlyList<IAttackable> GetVictims(ImperialGuardianMonsterSkill skill, IAttackable target)
        => skill.Radius <= 0
            ? [target]
            : [.. this.Monster.CurrentMap.GetAttackablesInRange(skill.IsAroundMonster ? this.Monster.Position : target.Position, skill.Radius)
                .Where(x => x is { Kind: CombatantKind.Player, IsAlive: true, IsTeleporting: false, IsInSafezone: false })];

    private async ValueTask ShowAsync(IAttackable target, short skillNumber)
        => await this.Monster.CurrentMap.NotifyAsync(
            this.Monster,
            x => x.ShowAsync<IImperialGuardianViewPlugIn>(view => view.ShowMonsterSkillAsync(this.Monster, target, skillNumber))).ConfigureAwait(false);

    private async ValueTask CheckRageAsync()
    {
        if (this.IsFurious
            || settings.RageHealthPercentage <= 0
            || !this.Monster.IsAlive
            || !settings.RageMonsterNumbers.Contains(this.Monster.Definition.Number)
            || this.Monster.CurrentHealth * 100.0 > this.Monster.Attributes[Stats.MaximumHealth] * (double)settings.RageHealthPercentage)
        {
            return;
        }

        this.IsFurious = true;
        foreach (var attribute in new[] { Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.DefenseBase })
        {
            this.Monster.Attributes.AddElement(new ConstantElement(settings.RageBonus), attribute);
        }

        await this.ShowAsync(this.Monster, settings.RageSkillNumber).ConfigureAwait(false);
    }
}
