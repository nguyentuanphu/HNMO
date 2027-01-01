// <copyright file="RageSkillAttackAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>
/// Action for rage attacks.
/// </summary>
public class RageSkillAttackAction
{
    /// <summary>
    /// The maximum number of targets per attack.
    /// </summary>
    public const int MaximumTargetsPerAttack = 5;

    /// <summary>
    /// How many cells beyond the skill's range an explicit target may stand, as for the targeted skills: the client
    /// casts from up to 1.2 times the range (GetSkillDistance * 1.2), and Dark Side from anywhere, and positions can
    /// be a step out of sync.
    /// </summary>
    public const int RangeTolerance = 2;

    private const int HitsPerTarget = 2;

    /// <summary>
    /// Determines whether an explicit target of a rage fighter skill is in reach.
    /// </summary>
    /// <param name="player">The position of the player.</param>
    /// <param name="target">The position of the target.</param>
    /// <param name="range">The range of the skill.</param>
    /// <returns><c>true</c>, if the target is within the range plus <see cref="RangeTolerance"/>.</returns>
    public static bool IsTargetInReach(Point player, Point target, int range)
    {
        return player.EuclideanDistanceTo(target) <= range + RangeTolerance;
    }

    /// <summary>
    /// Selects the targets of a rage attack: the explicit target first, then the
    /// nearest other monsters around the <paramref name="searchCenter"/>.
    /// </summary>
    /// <param name="player">The attacking player.</param>
    /// <param name="explicitTarget">The explicit target, if any.</param>
    /// <param name="searchCenter">The point around which the additional targets are searched.</param>
    /// <param name="candidates">The attackables in range of the <paramref name="searchCenter"/>.</param>
    /// <returns>The selected targets, at most <see cref="MaximumTargetsPerAttack"/>.</returns>
    public static List<IAttackable> SelectTargets(IAttackable player, IAttackable? explicitTarget, Point searchCenter, IEnumerable<IAttackable> candidates)
    {
        var targets = new List<IAttackable>(MaximumTargetsPerAttack);
        if (explicitTarget is not null && explicitTarget != player && IsSelectableTarget(explicitTarget))
        {
            targets.Add(explicitTarget);
        }

        targets.AddRange(
            candidates
                .Where(t => t != explicitTarget && t != player && IsSelectableTarget(t))
                .Where(t => t is not Player)
                .OrderBy(t => t.GetDistanceTo(searchCenter))
                .Take(MaximumTargetsPerAttack - targets.Count));
        return targets;
    }

    private static bool IsSelectableTarget(IAttackable target) =>
        target.IsAlive && (target.CurrentMap is null || !target.IsAtSafezone());

    /// <summary>
    /// Attacks the target with a rage skill.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="explicitTargetId">The explicit target identifier.</param>
    /// <param name="skillId">The skill identifier.</param>
    public async ValueTask AttackAsync(Player player, ushort explicitTargetId, ushort skillId)
    {
        if (player.CurrentMap is not { } map)
        {
            // The player is changing the map, e.g. by a warp.
            return;
        }

        var explicitTarget = player.GetObject(explicitTargetId) as IAttackable;
        if (explicitTarget is not null && (!explicitTarget.IsAlive || explicitTarget.IsAtSafezone()))
        {
            explicitTarget = null;
        }

        if (player.SkillList is null || player.SkillList.GetSkill(skillId) is not { Skill: { } usedSkill } skill)
        {
            return;
        }

        var effectiveRange = (short)SeasonRules.S6S9QuirksEvaluator.EvaluateRfSkillRange(
            SeasonRules.S6S9QuirksEvaluator.CurrentSeasonKey,
            DeveloperHub.EvaluateFeaturePolicy(),
            LiveReload.QuirksAndFunSettingsStore.Load().S6S9Quirks,
            usedSkill.Number,
            usedSkill.Range);
        if (explicitTarget is not null && !IsTargetInReach(player.Position, explicitTarget.Position, effectiveRange))
        {
            return;
        }

        // The additional targets are searched around the explicit target, so the skill also hits
        // a group of monsters when the fighter attacks it from the maximum distance.
        var searchCenter = explicitTarget?.Position ?? player.Position;
        var targets = SelectTargets(
            player,
            explicitTarget,
            searchCenter,
            map.GetAttackablesInRange(searchCenter, effectiveRange).Where(t => t.IsAlive && !t.IsAtSafezone()));

        await player.InvokeViewPlugInAsync<IShowRageAttackRangePlugIn>(p => p.ShowRageAttackRangeAsync(skillId, targets)).ConfigureAwait(false);

        if (!targets.Any())
        {
            return;
        }

        if (!await AttackActionValidator.CanAttackAsync(player, usedSkill).ConfigureAwait(false))
        {
            return;
        }

        // Dark Side pays its mana and AG here: the client sends no other skill request for it.
        if (!await player.TryConsumeForSkillAsync(skill).ConfigureAwait(false))
        {
            return;
        }

        if (explicitTarget is null)
        {
            await player.ForEachWorldObserverAsync<IShowRageAttackPlugIn>(p => p.ShowAttackAsync(player, targets.First(), skillId), true).ConfigureAwait(false);
        }

        bool isCombo = false;
        if (player.ComboState is { } comboState)
        {
            isCombo = await comboState.RegisterSkillAsync(skill.Skill).ConfigureAwait(false);
            if (isCombo)
            {
                await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(p => p.ShowComboAnimationAsync(player, explicitTarget), true).ConfigureAwait(false);
            }
        }

        _ = this.RunAttacksAsync(player, skill, targets, isCombo);
    }

    private async ValueTask RunAttacksAsync(Player player, SkillEntry skill, List<IAttackable> targets, bool isCombo)
    {
        try
        {
            for (int i = 0; i < HitsPerTarget; i++)
            {
                await Task.Delay(200).ConfigureAwait(false);
                foreach (var target in targets)
                {
                    if (!player.IsAlive || player.IsAtSafezone() || !target.IsAlive || target.IsAtSafezone())
                    {
                        continue;
                    }

                    var hitInfo = await target.AttackByAsync(player, skill, isCombo).ConfigureAwait(false);
                    if (hitInfo is not null)
                    {
                        player.RecordAttackOn(target);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Error running rage attack.");
        }
    }
}