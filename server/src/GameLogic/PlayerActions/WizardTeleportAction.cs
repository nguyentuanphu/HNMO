// <copyright file="WizardTeleportAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.ComponentModel;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>
/// Action to warp to another place through a gate.
/// </summary>
public class WizardTeleportAction
{
    private const ushort TeleportSkillId = 6;
    private const ushort TeleportTargetSkillId = 15;

    private static readonly short[] PreventingMagicEffects =
    {
        0x39, // Stone
        0x3D, // Stun
        0x41, // Sleep / Immobilize
        0x48, // Sleep
        0x92, // Freeze2
        0x93, // Earth Binds
    };

    /// <summary>Cooldown between DW Teleport casts when LegacyDwTeleportNoCooldown is OFF.</summary>
    private static readonly TimeSpan DefaultTeleportCooldown = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Tries to teleport to the specified target with the teleport skill.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    public async ValueTask TryTeleportWithSkillAsync(Player player, Point target)
    {
        var nowUtc = DateTime.UtcNow;
        var bypassCooldown = SeasonRules.S6S9QuirksEvaluator.CanBypassDwTeleportCooldown(
            SeasonRules.S6S9QuirksEvaluator.CurrentSeasonKey,
            DeveloperHub.EvaluateFeaturePolicy(),
            LiveReload.QuirksAndFunSettingsStore.Load().S6S9Quirks,
            hasRequiredMana: true,
            isDestinationValid: true);
        var isCoolingDown = !bypassCooldown
            && player.SkillLastUses.TryGetValue((short)TeleportSkillId, out var lastUse)
            && nowUtc - lastUse < DefaultTeleportCooldown;

        if (!isCoolingDown
            && !player.IsAtSafezone()
            && player.IsActive()
            && player.SkillList?.GetSkill(TeleportSkillId) is { } skillEntry
            && skillEntry.Skill is { } skill
            && player.CurrentMap!.Terrain.WalkMap[target.X, target.Y]
            && !player.CurrentMap.Terrain.SafezoneMap[target.X, target.Y]
            && player.IsInRange(target, skill.Range)
            && CanPlayerBeTeleported(player)
            && !IsTeleportPreventedByPlugIns(player, target)
            && await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false))
        {
            player.SkillLastUses[(short)TeleportSkillId] = nowUtc;
            _ = DetachedTask.Run(() => player.TeleportAsync(target, skill));
        }
        else
        {
            await player.InvokeViewPlugInAsync<ITeleportPlugIn>(p => p.ShowTeleportedAsync(player.Position)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Tries to teleport the target with the 'Teleport Ally' skill.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="targetId">The target identifier.</param>
    /// <param name="target">The target.</param>
    public async ValueTask TryTeleportTargetWithSkillAsync(Player player, ushort targetId, Point target)
    {
        if (!player.IsAtSafezone()
            && player.IsActive()
            && player.SkillList?.GetSkill(TeleportTargetSkillId) is { } skillEntry
            && skillEntry.Skill is { } skill
            && player.Party is not null
            && player.CurrentMap!.Terrain.WalkMap[target.X, target.Y]
            && !player.CurrentMap.Terrain.SafezoneMap[target.X, target.Y]
            && await player.GetObservingPlayerWithIdAsync(targetId).ConfigureAwait(false) is { } targetPlayer
            && targetPlayer.Party == player.Party
            && targetPlayer.IsActive()
            && CanPlayerBeTeleported(player)
            && CanPlayerBeTeleported(targetPlayer)
            && player.IsInRange(targetPlayer, skill.Range)
            && targetPlayer.IsInRange(target, skill.Range + 1)
            && !IsTeleportPreventedByPlugIns(targetPlayer, target)
            && await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false))
        {
            _ = DetachedTask.Run(() => targetPlayer.TeleportAsync(target, skill));
        }
    }

    private static bool CanPlayerBeTeleported(Player player)
    {
        return !AttackActionValidator.IsIncapacitated(player)
               && (player.Attributes?[Stats.IsFrozen] ?? 0) <= 0
               && !player.MagicEffectList.ContainsAnyEffect(PreventingMagicEffects);
    }

    private static bool IsTeleportPreventedByPlugIns(Player player, Point target)
    {
        if (player.GameContext.PlugInManager.GetPlugInPoint<IPlayerTeleportRestrictionPlugIn>() is not { } plugInPoint)
        {
            return false;
        }

        var eventArgs = new CancelEventArgs();
        plugInPoint.CheckTeleport(player, target, eventArgs);
        return eventArgs.Cancel;
    }
}
