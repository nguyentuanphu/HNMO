// <copyright file="WizardTeleportAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.ComponentModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Teleports the player, or a member of its party, with a skill.</summary>
/// <remarks>
/// Unconfirmed: nobody teleports from or into the safe zone; the place must be within the range of the skill without a tolerance, for a
/// party member as seen from the player; when it's refused, the client is put back to its place.
/// </remarks>
public class WizardTeleportAction
{
    private const ushort Teleport = 6;
    private const ushort TeleportAlly = 15;

    /// <summary>Teleports the player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public async ValueTask TryTeleportWithSkillAsync(Player player, Point target)
    {
        if (player.SkillList?.GetSkill(Teleport) is { } skill && CanTeleport(player, player, skill, target) && SkillUse.TryBegin(player, skill))
        {
            await SkillUse.ShowAsync(player, player, skill.Skill!, true).ConfigureAwait(false);
            await player.TeleportAsync(target).ConfigureAwait(false);
        }
        else if (player.IsAlive)
        {
            await player.MoveAsync(player.Position).ConfigureAwait(false);
        }
    }

    /// <summary>Teleports a member of the party.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targetId">The number of the member.</param>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public async ValueTask TryTeleportTargetWithSkillAsync(Player player, ushort targetId, Point target)
    {
        if (player.SkillList?.GetSkill(TeleportAlly) is { } skill
            && player.CurrentMap?.GetObject(targetId) is Player member
            && member != player
            && player.Party is { } party
            && member.Party == party
            && SkillUse.IsInReach(player, member, skill.Skill!.Range)
            && CanTeleport(player, member, skill, target)
            && SkillUse.TryBegin(player, skill))
        {
            await SkillUse.ShowAsync(player, member, skill.Skill, true).ConfigureAwait(false);
            await member.TeleportAsync(target).ConfigureAwait(false);
        }
    }

    private static bool CanTeleport(Player player, Player moved, SkillEntry skill, Point target)
        => player.CurrentMap is { } map
            && SkillUse.CanAct(moved)
            && moved.Attributes![Stats.IsFrozen] <= 0
            && !moved.IsInSafezone
            && !player.GameContext.SkillRules.IsTeleportLocked(map.Definition)
            && PlugIns.CastleSiegePlugIn.GetContext(player.GameContext)?.Battle.IsTeleportBlocked(map, moved.Position, target) is not true
            && map.Terrain.WalkMap[target.X, target.Y]
            && !map.Terrain.SafezoneMap[target.X, target.Y]
            && SkillUse.IsNear(player.Position, target, skill.Skill!.Range)
            && !IsPrevented(moved, target);

    private static bool IsPrevented(Player player, Point target)
    {
        var args = new CancelEventArgs();
        player.GameContext.PlugInManager.GetPlugInPoint<IPlayerTeleportRestrictionPlugIn>()?.PlayerTeleporting(player, target, args);
        return args.Cancel;
    }
}
