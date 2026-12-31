// <copyright file="HitAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views.World;

/// <summary>
/// Action to hit targets without a skill with pure melee damage.
/// </summary>
public class HitAction
{
    /// <summary>The reach of a bow or crossbow, the same as in the clients.</summary>
    private const int BowReach = 6;

    /// <summary>The reach of all other weapons; the clients use 1.8 fields, with a spear 2.2.</summary>
    private const int MeleeReach = 3;

    /// <summary>The positions of client and server differ while somebody walks; skills have the same tolerance.</summary>
    private const int PositionTolerance = 2;

    /// <summary>
    /// Hits the specified target by the specified player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="attackAnimation">The attack animation.</param>
    /// <param name="lookingDirection">The looking direction.</param>
    public async ValueTask HitAsync(Player player, IAttackable target, byte attackAnimation, Direction lookingDirection)
    {
        if (!await AttackActionValidator.CanAttackAsync(player, null).ConfigureAwait(false))
        {
            return;
        }

        if (target.IsAtSafezone())
        {
            return;
        }

        if (target is IObservable targetAsObservable)
        {
            using var readerLock = await targetAsObservable.ObserverLock.ReaderLockAsync().ConfigureAwait(false);
            if (!targetAsObservable.Observers.Contains(player))
            {
                // Target out of range
                return;
            }
        }

        if (!player.IsInRange(target.Position, GetReach(player) + PositionTolerance))
        {
            // The target's position might be out of sync, so the client gets the current one again, as for skills.
            if (target is not ISupportWalk { IsWalking: true })
            {
                await player.InvokeViewPlugInAsync<IObjectMovedPlugIn>(p => p.ObjectMovedAsync(target, MoveType.Instant)).ConfigureAwait(false);
            }

            return;
        }

        player.Rotation = lookingDirection;
        var hitInfo = await target.AttackByAsync(player, null, false).ConfigureAwait(false);
        if (hitInfo is not null)
        {
            player.RecordAttackOn(target);
        }
        if (hitInfo is { SkillEntry.Skill: not null } hit)
        {
            var success = await target.TryApplyElementalEffectsAsync(player, hit.SkillEntry, hit).ConfigureAwait(false);
            await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, target, hit.SkillEntry.Skill, success), true).ConfigureAwait(false);
            return;
        }

        if (player.Attributes?[Stats.TransformationSkin] is { } skin and not 0
            && await this.ApplySkinnedMonstersSkillAsync(player, target, (short)skin).ConfigureAwait(false) is var (skill, effectApplied))
        {
            await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowSkillAnimationAsync(player, target, skill, effectApplied), true).ConfigureAwait(false);
            return;
        }

        await player.ForEachWorldObserverAsync<IShowAnimationPlugIn>(p => p.ShowAnimationAsync(player, attackAnimation, target, lookingDirection), false).ConfigureAwait(false);
    }

    private static int GetReach(Player player)
        => player.Attributes is { } attributes && (attributes[Stats.IsBowEquipped] > 0 || attributes[Stats.IsCrossBowEquipped] > 0)
            ? BowReach
            : MeleeReach;

    private async ValueTask<(Skill Skill, bool EffectApplied)?> ApplySkinnedMonstersSkillAsync(Player player, IAttackable target, short skin)
    {
        var effectApplied = false;
        if (player.GameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == skin)?.AttackSkill
            is not { ElementalModifierTarget: not null } skill)
        {
            return null;
        }

        var modifier = skill.ElementalModifierTarget!;
        var resistance = target.Attributes[modifier];
        if (resistance >= 255 || !Rand.NextRandomBool(1 / (resistance + 1)))
        {
            return (skill, effectApplied);
        }

        // Currently, we just support one effect for monsters.
        // E.g. Poison for Poison BullFighters.
        if (skill.MagicEffectDef is { Duration: not null } effectDefinition
            && !target.MagicEffectList.ContainsEffect(effectDefinition.Number)
            && effectDefinition.PowerUpDefinitions.FirstOrDefault() is { Boost: not null } powerUpDef)
        {
            var powerUp = target.Attributes.CreateElement(powerUpDef);
            var powerUpDuration = target.Attributes.CreateDurationElement(effectDefinition.Duration);
            var magicEffect = powerUpDef.TargetAttribute == Stats.IsPoisoned
                ? new PoisonMagicEffect(powerUp, effectDefinition, TimeSpan.FromSeconds(powerUpDuration.Value), player, target)
                : new MagicEffect(powerUp, effectDefinition, TimeSpan.FromSeconds(powerUpDuration.Value));
            await target.MagicEffectList.AddEffectAsync(magicEffect).ConfigureAwait(false);
            effectApplied = true;
        }

        if (modifier == Stats.LightningResistance)
        {
            await target.MoveRandomlyAsync().ConfigureAwait(false);
        }

        return (skill, effectApplied);
    }
}