// <copyright file="TargetedSkillDefaultPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;

/// <summary>Performs every skill on a target which has no plug-in of its own: attacks, effects, healing and summoned monsters.</summary>
/// <remarks>
/// Missing: how much a master skill strengthens a lasting effect which has no value of its own. Unconfirmed: the client learns nothing of
/// a refused skill; a skill which also reaches others takes them in the order of the map; an effect which is only meant for the player
/// itself, its party or players is friendly, and works in the safe zone, too.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.TargetedSkillDefaultPlugin_Name), Description = nameof(PlugInResources.TargetedSkillDefaultPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("eb2949fb-5ed2-407e-a4e8-e3015ed5692b")]
public class TargetedSkillDefaultPlugin : TargetedSkillPluginBase
{
    private static readonly Dictionary<AttributeDefinition, AttributeDefinition> Maxima = new()
    {
        [Stats.CurrentHealth] = Stats.MaximumHealth,
        [Stats.CurrentMana] = Stats.MaximumMana,
        [Stats.CurrentShield] = Stats.MaximumShield,
        [Stats.CurrentAbility] = Stats.MaximumAbility,
    };

    /// <inheritdoc />
    public override short Key => 0;

    /// <inheritdoc />
    public override ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (player.SkillList?.GetSkill(skillId) is not { Skill: { } skill } entry)
        {
            return default;
        }

        if (SummonSkills.GetMonsterNumber(skill.Number, number => FindMonster(player, number) is not null) is { } summoned)
        {
            return SummonAsync(player, entry, FindMonster(player, summoned)!);
        }

        return skill.SkillType switch
        {
            SkillType.Buff or SkillType.Regeneration => this.SupportAsync(player, target, entry),
            _ when this.IsAttack(skill) => this.AttackAsync(player, target, entry),
            _ => default,
        };
    }

    /// <summary>Heals somebody. It isn't checked whether the player can do it, and it costs nothing.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">Who is healed.</param>
    /// <param name="entry">The learned skill.</param>
    /// <param name="effect">The effect of the skill.</param>
    internal static void Heal(Player player, IAttackable target, SkillEntry entry, MagicEffectDefinition effect)
    {
        foreach (var (attribute, value) in player.GetEffectValues(effect))
        {
            var amount = value * (1 + (entry.CalculateValue() / 100));
            if (amount <= 0 || !Maxima.TryGetValue(attribute, out var maximum))
            {
                continue;
            }

            if (target is Player other)
            {
                other.Recover(attribute, maximum, amount);
            }
            else if (attribute == Stats.CurrentHealth)
            {
                target.Heal((uint)amount);
            }
        }
    }

    /// <summary>Determines whether the skill hits its target directly.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if it does.</returns>
    protected virtual bool IsAttack(Skill skill) => skill.SkillType is SkillType.DirectHit or SkillType.CastleSiegeSkill or SkillType.CastleSiegeSpecial or SkillType.AreaSkillExplicitTarget;

    /// <summary>Gets the targets of an attack.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target which the client named. The player can attack it.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The targets. The player may not be able to attack all of them.</returns>
    protected virtual IEnumerable<IAttackable> GetTargets(Player player, IAttackable target, Skill skill)
    {
        var map = player.CurrentMap!;
        return skill.Target switch
        {
            SkillTarget.ExplicitWithImplicitInRange => map.GetAttackablesInRange(target.Position, skill.ImplicitTargetRange).Where(x => x != target).Prepend(target),
            SkillTarget.ImplicitPlayersInRange => map.GetAttackablesInRange(player.Position, GetImplicitRange(skill)).Where(x => x.Kind == CombatantKind.Player),
            SkillTarget.ImplicitNpcsInRange => map.GetAttackablesInRange(player.Position, GetImplicitRange(skill)).Where(x => x.Kind != CombatantKind.Player),
            SkillTarget.ImplicitAllInRange => map.GetAttackablesInRange(player.Position, GetImplicitRange(skill)),
            _ => [target],
        };
    }

    /// <summary>Gets what the skill adds to its effect.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The learned skill.</param>
    /// <returns>The additions.</returns>
    protected virtual IReadOnlyList<EffectPowerUp> GetAdditionalPowerUps(Player player, SkillEntry skill) => [];

    private static int GetImplicitRange(Skill skill) => skill.ImplicitTargetRange > 0 ? skill.ImplicitTargetRange : skill.Range;

    private static MonsterDefinition? FindMonster(Player player, short number) => player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == number);

    private static async ValueTask SummonAsync(Player player, SkillEntry entry, MonsterDefinition monster)
    {
        if (SkillUse.TryBegin(player, entry))
        {
            await SkillUse.ShowAsync(player, player, entry.Skill!, true).ConfigureAwait(false);
            await player.SummonAsync(monster).ConfigureAwait(false);
        }
    }

    private static IEnumerable<IAttackable> GetPartyMembers(Player player) => player.Party?.PartyList.OfType<Player>() ?? [player];

    private static bool IsFriendly(Skill skill)
        => skill.SkillType == SkillType.Regeneration || skill.TargetRestriction != SkillTargetRestriction.Undefined || skill.Target is SkillTarget.ImplicitParty or SkillTarget.ImplicitPlayer;

    private static bool IsAllowed(Player player, IAttackable target, Skill skill) => skill.TargetRestriction switch
    {
        SkillTargetRestriction.Self => target == player,
        SkillTargetRestriction.Party => target == player || GetPartyMembers(player).Contains(target),
        SkillTargetRestriction.Player => target.Kind == CombatantKind.Player,
        _ => true,
    };

    private async ValueTask AttackAsync(Player player, IAttackable target, SkillEntry entry)
    {
        var skill = entry.Skill!;
        var isTargetNamed = skill.Target is SkillTarget.Undefined or SkillTarget.Explicit or SkillTarget.ExplicitWithImplicitInRange;
        if (isTargetNamed && !(IsAllowed(player, target, skill) && SkillUse.CanAttack(player, target, skill.Range)))
        {
            if (IsAllowed(player, target, skill) && target is { IsAlive: true, IsTeleporting: false } && target.CurrentMap == player.CurrentMap && !SkillUse.IsInReach(player, target, skill.Range))
            {
                await player.ResynchronizeOutOfRangeAsync().ConfigureAwait(false);
            }

            return;
        }

        if (!SkillUse.TryBegin(player, entry))
        {
            return;
        }

        var isCombo = player.RegisterForCombo(entry);
        await SkillUse.ShowAsync(player, target, skill, false, isCombo).ConfigureAwait(false);
        if (skill.MovesToTarget && isTargetNamed)
        {
            await player.MoveAsync(target.Position).ConfigureAwait(false);
        }

        var center = target.Position;
        foreach (var other in this.GetTargets(player, target, skill).ToList())
        {
            if ((other == target && isTargetNamed) || SkillUse.CanAttack(player, other, Math.Max((int)skill.Range, GetImplicitRange(skill))))
            {
                await SkillUse.HitAsync(player, other, entry, center, isCombo).ConfigureAwait(false);
                if (skill.MovesTarget
                    && other.IsAlive
                    && other is IMovable { CurrentMap: { } map } movable
                    && ElementalGate.GetRandomMove(other.Position, map.Terrain, player.Random) is { } place)
                {
                    await movable.MoveAsync(place).ConfigureAwait(false);
                }
            }
        }
    }

    private async ValueTask SupportAsync(Player player, IAttackable target, SkillEntry entry)
    {
        var skill = entry.Skill!;
        if (skill.TargetRestriction == SkillTargetRestriction.Self || skill.Target == SkillTarget.ImplicitPlayer)
        {
            target = player;
        }

        var targets = (skill.Target == SkillTarget.ImplicitParty ? GetPartyMembers(player) : [target])
            .Where(x => IsAllowed(player, x, skill) && (x == player || IsFriendly(skill) ? SkillUse.IsInReach(player, x, GetImplicitRange(skill)) : SkillUse.CanAttack(player, x, skill.Range)))
            .ToList();
        if (targets.Count == 0 || player.SkillList?.GetAttackSkill(entry) is not { Effect: { } effect } attack || !SkillUse.TryBegin(player, entry))
        {
            return;
        }

        player.RegisterForCombo(entry);
        attack = attack with { AdditionalPowerUps = this.GetAdditionalPowerUps(player, entry) };
        foreach (var other in targets)
        {
            var isApplied = true;
            if (skill.SkillType == SkillType.Regeneration)
            {
                Heal(player, other, entry, effect);
            }
            else
            {
                isApplied = await player.ApplyEffectAsync(other, attack).ConfigureAwait(false);
            }

            await SkillUse.ShowAsync(player, other, skill, isApplied).ConfigureAwait(false);
        }
    }
}
