// <copyright file="RageSkillAttackAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>Uses a skill of the rage fighter. The client is told whom it can hit, and names the targets of each hit afterwards.</summary>
/// <remarks>Unconfirmed: the others are searched around the named target, or around the player without one, as far as the skill reaches.</remarks>
public class RageSkillAttackAction
{
    /// <summary>The most targets of one use.</summary>
    public const int MaximumTargetsPerAttack = 5;

    /// <summary>How many tiles a target can be farther away, because it moves meanwhile.</summary>
    public const int RangeTolerance = 2;

    /// <summary>The delay between the first and second hit of a rage fighter range skill.</summary>
    public static readonly TimeSpan SecondHitDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>Determines whether a target is near enough.</summary>
    /// <param name="player">The place of the player.</param>
    /// <param name="target">The place of the target.</param>
    /// <param name="range">The range of the skill.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsTargetInReach(Point player, Point target, int range) => SkillUse.IsNear(player, target, range + RangeTolerance);

    /// <summary>Selects the targets: the named one, and then the nearest other non-player targets.</summary>
    /// <param name="player">The player.</param>
    /// <param name="explicitTarget">The named target, if there is one.</param>
    /// <param name="searchCenter">The place around which the others are.</param>
    /// <param name="candidates">The others.</param>
    /// <returns>Up to five targets.</returns>
    /// <remarks>Unconfirmed: the nearest ones first.</remarks>
    public static List<IAttackable> SelectTargets(IAttackable player, IAttackable? explicitTarget, Point searchCenter, IEnumerable<IAttackable> candidates)
    {
        IEnumerable<IAttackable> others = candidates
            .Where(static x => x.Kind != CombatantKind.Player)
            .OrderBy(x => searchCenter.EuclideanDistanceTo(x.Position));
        return [.. (explicitTarget is null ? others : others.Prepend(explicitTarget)).Where(x => x != player && x.IsAlive).Distinct().Take(MaximumTargetsPerAttack)];
    }

    /// <summary>Uses a skill.</summary>
    /// <param name="player">The player.</param>
    /// <param name="explicitTargetId">The number of the named target.</param>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns>The task.</returns>
    public async ValueTask AttackAsync(Player player, ushort explicitTargetId, ushort skillId)
    {
        if (player.SkillList?.GetSkill(skillId) is not { Skill: { } skill } entry
            || player.CurrentMap is not { } map
            || player.IsInSafezone)
        {
            return;
        }

        var named = map.GetObject(explicitTargetId) as IAttackable;
        if (named is not null && !(IsTargetInReach(player.Position, named.Position, skill.Range) && SkillUse.CanAttack(player, named, skill.Range)))
        {
            named = null;
        }

        var center = named?.Position ?? player.Position;
        var targets = SelectTargets(
            player,
            named,
            center,
            SkillUse.GetEnemies(player, center, skill.Range).Where(x => IsTargetInReach(player.Position, x.Position, skill.Range)));
        if (targets.Count == 0)
        {
            await player.InvokeViewPlugInAsync<IShowRageAttackRangePlugIn>(x => x.ShowRageAttackRangeAsync(skillId, targets)).ConfigureAwait(false);
            return;
        }

        if (!await SkillUse.IsInTimeAsync(player, skill).ConfigureAwait(false) || !SkillUse.TryBegin(player, entry))
        {
            return;
        }

        player.SkillHitValidator.RegisterArea(skillId, center, skill.Range);
        var isCombo = player.RegisterForCombo(entry);
        await player.InvokeViewPlugInAsync<IShowRageAttackRangePlugIn>(x => x.ShowRageAttackRangeAsync(skillId, targets)).ConfigureAwait(false);

        if (skill.SkillType == SkillType.AreaSkillExplicitHits
            || player.SkillList?.GetAttackSkill(entry) is not { } attack)
        {
            return;
        }

        await HitTargetsAsync(player, map, targets, attack, isCombo).ConfigureAwait(false);
        player.RunInBackground(async () =>
        {
            await player.GameContext.Clock.Delay(SecondHitDelay).ConfigureAwait(false);
            await HitTargetsAsync(player, map, targets, attack, isCombo).ConfigureAwait(false);
        });
    }

    private static async ValueTask HitTargetsAsync(Player player, GameMap map, IReadOnlyList<IAttackable> targets, AttackSkill attack, bool isCombo)
    {
        if (!player.IsAlive || player.IsInSafezone || player.CurrentMap != map)
        {
            return;
        }

        foreach (var target in targets)
        {
            if (target.IsAlive && !target.IsInSafezone && target.CurrentMap == map && !player.IsInSafezone && player.CurrentMap == map)
            {
                await player.AttackAsync(target, attack, isCombo).ConfigureAwait(false);
            }
        }
    }
}
