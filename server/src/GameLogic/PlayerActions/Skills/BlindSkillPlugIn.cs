// <copyright file="BlindSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Views.World;
using HNMO.PlugIns;

/// <summary>
/// Blind (461, Dimension Master master skill) and its strengthener (463): blinds the target and the attackable ones next to it
/// for 7 seconds, which lowers their attack success rate; no damage; cool time 10 seconds. The strengthener adds its chance
/// to stun each of them for 2 seconds (<see cref="MasterSkillProcs"/>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BlindSkillPlugIn_Name), Description = nameof(PlugInResources.BlindSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0A452AA1-C0A7-475B-BDE9-2DD5F88C34AD")]
public class BlindSkillPlugIn : CooldownSkillPlugInBase
{
    /// <summary>The range around the target of the other blinded ones.</summary>
    internal const int AreaRange = 1;

    /// <inheritdoc />
    public override short Key => 461;

    /// <inheritdoc />
    protected override TimeSpan Cooldown => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Blinds the targets: the main target and the attackable ones within <see cref="AreaRange"/> of it.
    /// </summary>
    /// <param name="player">The caster.</param>
    /// <param name="target">The main target.</param>
    /// <param name="skillEntry">The skill entry.</param>
    /// <returns>The blinded targets.</returns>
    internal static async ValueTask<IReadOnlyList<IAttackable>> BlindAsync(Player player, IAttackable target, SkillEntry skillEntry)
    {
        var targets = new List<IAttackable> { target };
        if (target.CurrentMap is { } map)
        {
            targets.AddRange(map.GetAttackablesInRange(target.Position, AreaRange)
                .Where(a => a != target && a != player && a.IsAlive && a.CheckSkillTargetRestrictions(player, skillEntry.Skill!)
                            && (a is not Player other || other.MayBeHitBy(player))));
        }

        var blinded = new List<IAttackable>();
        foreach (var victim in targets)
        {
            if (!victim.IsAlive || skillEntry.Skill?.MagicEffectDef is not { } effect || victim.MagicEffectList.ContainsEffect(effect.Number))
            {
                continue;
            }

            await victim.ApplyMagicEffectAsync(player, skillEntry).ConfigureAwait(false);
            await MasterSkillProcs.ApplyAsync(player, victim, skillEntry).ConfigureAwait(false);
            blinded.Add(victim);
        }

        return blinded;
    }

    /// <inheritdoc />
    protected override async ValueTask PerformCooledSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (AttackActionValidator.IsIncapacitated(player)
            || player.SkillList?.GetSkill(skillId) is not { Skill: { } skill } skillEntry
            || player.IsAtSafezone()
            || !target.IsActive()
            || !target.IsAlive
            || !target.CheckSkillTargetRestrictions(player, skill)
            || (target is Player victim && (victim == player || !victim.MayBeHitBy(player)))
            || !player.IsInRange(target.Position, skill.Range + 2)
            || !await AttackActionValidator.CanAttackAsync(player, skill).ConfigureAwait(false)
            || !await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false))
        {
            return;
        }

        var blinded = await BlindAsync(player, target, skillEntry).ConfigureAwait(false);
        await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, target, skill, blinded.Count > 0), true).ConfigureAwait(false);
    }
}
