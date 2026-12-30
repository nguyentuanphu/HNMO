// <copyright file="PartyHealingSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using HNMO.PlugIns;

/// <summary>
/// Party Healing (426, High Elf master skill) and its strengthener (429): heals the target like Heal, then up to 3 more party
/// members around the target, each 20 % less than the one before; cool time 10 seconds.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyHealingSkillPlugIn_Name), Description = nameof(PlugInResources.PartyHealingSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("08A8506B-E491-44DE-B8DC-C079C005F3D2")]
public class PartyHealingSkillPlugIn : CooldownSkillPlugInBase
{
    /// <summary>The party members healed after the target.</summary>
    internal const int ExtraTargets = 3;

    /// <summary>The range around the target in which the party members are healed.</summary>
    internal const int Range = 3;

    /// <summary>The factor of each next heal.</summary>
    internal const float NextFactor = 0.8f;

    /// <inheritdoc />
    public override short Key => 426;

    /// <inheritdoc />
    protected override TimeSpan Cooldown => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Determines who is healed, in order: the target, then the nearest party members of the target around it.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <returns>The players to heal.</returns>
    internal static IReadOnlyList<Player> DetermineTargets(Player target)
    {
        var result = new List<Player> { target };
        if (target.Party is { } party)
        {
            result.AddRange(party.PartyList.OfType<Player>()
                .Where(p => p != target && p.IsActive() && !p.IsAtSafezone() && p.CurrentMap == target.CurrentMap && p.IsInRange(target.Position, Range))
                .OrderBy(p => p.GetDistanceTo(target))
                .Take(ExtraTargets));
        }

        return result;
    }

    /// <summary>
    /// Gets the health which the skill heals at full strength: Heal's 5 + energy / 5, plus the strengthener's percentage.
    /// </summary>
    /// <param name="player">The caster.</param>
    /// <param name="skillEntry">The skill entry.</param>
    /// <returns>The health.</returns>
    internal static float GetHealth(Player player, SkillEntry skillEntry)
    {
        var health = 0f;
        foreach (var powerUp in skillEntry.Skill?.MagicEffectDef?.PowerUpDefinitions.Where(p => p.TargetAttribute == Stats.CurrentHealth) ?? [])
        {
            health += player.Attributes!.CreateElement(powerUp).Value;
        }

        return health * (1 + (skillEntry.CalculateValue() / 100));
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

        var health = GetHealth(player, skillEntry);
        foreach (var healed in DetermineTargets(patient))
        {
            healed.Attributes!.Restore(Stats.CurrentHealth, Stats.MaximumHealth, health);
            await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, healed, skill, true), true).ConfigureAwait(false);
            health *= NextFactor;
        }
    }
}
