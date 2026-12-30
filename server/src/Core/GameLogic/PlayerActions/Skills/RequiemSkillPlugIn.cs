// <copyright file="RequiemSkillPlugIn.cs" company="HNMO">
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
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets a Requiem stun its targets.</summary>
/// <remarks>Missing in the spec: the exact stun chance and duration. Defaults match <see cref="MasterSkillProcs"/> stun duration (2s) with a 15% base chance plus <see cref="Stats.MasteryStunChance"/>.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.RequiemSkillPlugIn_Name), Description = nameof(PlugInResources.RequiemSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F1A4C8E-9B72-4D5F-A1B3-C6E7D8F90123")]
public class RequiemSkillPlugIn : IAreaSkillPlugIn
{
    /// <summary>Default base stun chance when no spec override is configured.</summary>
    public const double DefaultStunChance = 0.15;

    /// <summary>Default stun duration matching <see cref="MasterSkillProcs"/> stun effects.</summary>
    public static readonly TimeSpan DefaultStunDuration = TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public virtual short Key => 224;

    /// <summary>Gets the base stun chance for Requiem (0..1).</summary>
    public virtual double StunChance => DefaultStunChance;

    /// <summary>Gets the stun duration applied when Requiem procs.</summary>
    public virtual TimeSpan StunDuration => DefaultStunDuration;

    /// <inheritdoc />
    public ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
        => this.TryApplyStunAsync(attacker, target, hitInfo, Rand.GetRandomizer());

    /// <summary>Applies Requiem's stun chance using the supplied random source.</summary>
    /// <param name="attacker">The attacking combatant.</param>
    /// <param name="target">The hit target.</param>
    /// <param name="hitInfo">The hit info.</param>
    /// <param name="random">The randomizer to draw from.</param>
    /// <returns>The task.</returns>
    internal async ValueTask TryApplyStunAsync(IAttacker attacker, IAttackable target, HitInfo? hitInfo, IRandomizer random)
    {
        if (attacker is not Player player
            || !target.IsAlive
            || hitInfo is not { TotalDamage: > 0 }
            || target.HasEffect(MasterSkillProcs.StunEffectNumber))
        {
            return;
        }

        var bonus = Math.Max(0f, player.Attributes?[Stats.MasteryStunChance] ?? 0f);
        var normalizedBonus = bonus > 1f ? Math.Clamp(bonus / 100.0, 0.0, 1.0) : Math.Clamp(bonus, 0.0, 1.0);
        var totalChance = Math.Clamp(this.StunChance + normalizedBonus, 0.0, 1.0);
        if (totalChance <= 0.0 || !random.NextRandomBool(totalChance))
        {
            return;
        }

        await target.MagicEffectList.AddEffectAsync(new MagicEffect(
            new MagicEffectDefinition { Number = MasterSkillProcs.StunEffectNumber, Name = "Stun" },
            this.StunDuration,
            [new EffectPowerUp(Stats.IsStunned, new ConstantElement(1f))])).ConfigureAwait(false);
    }
}
