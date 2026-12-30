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

/// <summary>Lets a Requiem stun its targets using <see cref="Stats.MasteryStunChance"/>.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RequiemSkillPlugIn_Name), Description = nameof(PlugInResources.RequiemSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F1A4C8E-9B72-4D5F-A1B3-C6E7D8F90123")]
public class RequiemSkillPlugIn : IAreaSkillPlugIn
{
    /// <summary>Default stun duration applied when Requiem procs.</summary>
    public static readonly TimeSpan DefaultStunDuration = TimeSpan.FromSeconds(3);

    /// <inheritdoc />
    public virtual short Key => 224;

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

        var rawChance = Math.Max(0f, player.Attributes?[Stats.MasteryStunChance] ?? 0f);
        var chance = rawChance > 1f ? Math.Clamp(rawChance / 100.0, 0.0, 1.0) : Math.Clamp(rawChance, 0.0, 1.0);
        if (chance <= 0.0 || !random.NextRandomBool(chance))
        {
            return;
        }

        await target.MagicEffectList.AddEffectAsync(new MagicEffect(
            new MagicEffectDefinition { Number = MasterSkillProcs.StunEffectNumber, Name = "Stun" },
            this.StunDuration,
            [new EffectPowerUp(Stats.IsStunned, new ConstantElement(1f))])).ConfigureAwait(false);

        if (target is ISupportWalk { IsWalking: true } && target is IMovable movable)
        {
            await movable.MoveAsync(target.Position).ConfigureAwait(false);
        }
    }
}
