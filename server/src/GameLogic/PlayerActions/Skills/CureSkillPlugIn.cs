// <copyright file="CureSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Views.World;
using HNMO.PlugIns;

/// <summary>
/// Cure (425, High Elf master skill): takes the debuffs off a player (the caster or another one), cool time 3 seconds, the
/// skill data's <c>Delay</c> which both clients show (owner decision, 5 Dec 2026; the Season 9 tooltip said 20 seconds).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CureSkillPlugIn_Name), Description = nameof(PlugInResources.CureSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9B466CD8-A5FC-406E-990B-0C188C0CF77F")]
public class CureSkillPlugIn : CooldownSkillPlugInBase
{
    /// <summary>
    /// The effects which Cure takes away: poison, ice, freeze, defense reduction, stun, restriction, sleep, blind, requiem,
    /// bleeding, weakness, innovation, cold, decrease block and the weakening curse.
    /// </summary>
    internal static readonly IReadOnlySet<short> Debuffs = new HashSet<short> { 0x37, 0x38, 0x39, 0x3A, 0x3D, 0x41, 0x48, 0x49, 0x4A, 0x4B, 0x4C, 0x4D, 0x56, 132, 186 };

    /// <inheritdoc />
    public override short Key => 425;

    /// <inheritdoc />
    protected override TimeSpan Cooldown => TimeSpan.FromSeconds(3);

    /// <summary>
    /// Takes the debuffs off the target.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <returns>The number of removed effects.</returns>
    internal static async ValueTask<int> CureAsync(IAttackable target)
    {
        var removed = 0;
        foreach (var effect in target.MagicEffectList.GetActiveEffectsSnapshot().Where(e => Debuffs.Contains(e.Definition.Number)))
        {
            await effect.DisposeAsync().ConfigureAwait(false);
            removed++;
        }

        return removed;
    }

    /// <inheritdoc />
    protected override async ValueTask PerformCooledSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (target is not Player patient
            || player.IsAtSafezone()
            || patient.IsAtSafezone()
            || AttackActionValidator.IsIncapacitated(player)
            || player.SkillList?.GetSkill(skillId) is not { Skill: { } skill } skillEntry
            || !patient.IsActive()
            || !patient.CheckSkillTargetRestrictions(player, skill)
            || !player.IsInRange(patient.Position, skill.Range + 2)
            || !await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false))
        {
            return;
        }

        var cured = await CureAsync(patient).ConfigureAwait(false);
        await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, patient, skill, cured > 0), true).ConfigureAwait(false);
    }
}
