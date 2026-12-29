// <copyright file="AreaSkillAttackAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>Uses a skill on an area.</summary>
/// <remarks>
/// Missing in the spec: which random numbers decide about the hits. Here each target gets the least number of hits for sure, each further
/// one is a coin toss, and the chance of a hit gets smaller with each tile of distance. Unconfirmed: every hit of the skill which
/// completes a combo counts for it; Pollution goes on five times, one second apart, and costs nothing more.
/// </remarks>
public class AreaSkillAttackAction
{
    private const short Pollution = 225;
    private const int PollutionRepeats = 5;
    private static readonly TimeSpan PollutionInterval = TimeSpan.FromSeconds(1);
    private static readonly short[] ElectricSpikes = [65, 519];

    /// <summary>Uses a skill.</summary>
    /// <param name="player">The player.</param>
    /// <param name="extraTargetId">The number of the target which the client named, or 0.</param>
    /// <param name="skillId">The number of the skill.</param>
    /// <param name="targetAreaCenter">The place at which the skill is aimed.</param>
    /// <param name="rotation">The rotation of the player.</param>
    /// <param name="hitImplicitlyForExplicitSkill">Whether the server also selects the targets of skills for which the client usually names them.</param>
    /// <returns>The task.</returns>
    public async ValueTask AttackAsync(Player player, ushort extraTargetId, ushort skillId, Point targetAreaCenter, byte rotation, bool hitImplicitlyForExplicitSkill = false)
    {
        if (player.SkillList?.GetSkill(skillId) is not { Skill: { } skill } entry
            || skill.SkillType is SkillType.PassiveBoost or SkillType.Buff or SkillType.Regeneration
            || player.IsInSafezone)
        {
            return;
        }

        if (!SkillUse.IsNear(player.Position, targetAreaCenter, skill.Range + SkillUse.RangeTolerance))
        {
            await player.ResynchronizeOutOfRangeAsync().ConfigureAwait(false);
            return;
        }

        if (!await SkillUse.IsInTimeAsync(player, skill).ConfigureAwait(false)
            || !SkillUse.TryBegin(player, entry))
        {
            return;
        }

        rotation = AreaSkillTargetSelector.CorrectRotationForLockedTarget(player, skill, extraTargetId, rotation);
        player.SkillHitValidator.RegisterArea(skillId, targetAreaCenter, skill.Range);
        var isCombo = player.RegisterForCombo(entry);
        await player.ForEachWorldObserverAsync<IShowAreaSkillAnimationPlugIn>(x => x.ShowAreaSkillAnimationAsync(player, skill, targetAreaCenter, rotation), true).ConfigureAwait(false);
        if (isCombo)
        {
            await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(x => x.ShowComboAnimationAsync(player, null), true).ConfigureAwait(false);
        }

        var isHitByServer = skill.SkillType == SkillType.AreaSkillAutomaticHits
            || skill.SkillType == SkillType.AreaSkillExplicitTarget
            || (skill.SkillType == SkillType.AreaSkillExplicitHits && hitImplicitlyForExplicitSkill);
        if (!isHitByServer)
        {
            return;
        }

        var use = new AreaAttack(entry, targetAreaCenter, rotation, extraTargetId, isCombo);
        await HitAreaAsync(player, use).ConfigureAwait(false);
        if (skill.Number == Pollution)
        {
            var map = player.CurrentMap;
            player.RunInBackground(async () =>
            {
                for (var i = 0; i < PollutionRepeats; i++)
                {
                    await player.GameContext.Clock.Delay(PollutionInterval).ConfigureAwait(false);
                    if (player.CurrentMap != map || !player.IsAlive)
                    {
                        return;
                    }

                    await HitAreaAsync(player, use with { IsCombo = false }).ConfigureAwait(false);
                }
            });
        }
    }

    private static async ValueTask HitAreaAsync(Player player, AreaAttack use)
    {
        var skill = use.Entry.Skill!;
        var targets = AreaSkillTargetSelector.GetTargets(player, use.Center, skill, use.Rotation, use.ExtraTargetId);
        if (skill.SkillType == SkillType.AreaSkillExplicitTarget)
        {
            targets = targets.Where(x => x.Id == use.ExtraTargetId);
        }

        if (player.GameContext.PlugInManager.GetStrategy<short, IAreaSkillTargetFilter>(skill.Number) is { } filter)
        {
            targets = targets.Where(x => filter.IsTargetWithinBounds(player, x, use.Center, use.Rotation));
        }

        var hits = GetHits(player, skill.AreaSkillSettings, use, [.. targets]);
        if (hits.Count > 0 && ElectricSpikes.Contains(skill.Number) && player.Attributes![Stats.NearbyPartyMemberCount] > 0)
        {
            ShareElectricSpike(player);
        }

        if (skill.AreaSkillSettings is { UseDeferredHits: true } settings)
        {
            var scheduler = new DeferredHitScheduler(player, use.Entry, skill, settings, use.Center, use.Rotation, use.ExtraTargetId, GetExtraProjectiles(player), x => HitAsync(player, x, use));
            foreach (var (target, round) in hits)
            {
                await scheduler.DeliverHitAsync(target, settings.DelayBetweenHits * round, round).ConfigureAwait(false);
            }

            return;
        }

        foreach (var (target, _) in hits)
        {
            await HitAsync(player, target, use).ConfigureAwait(false);
        }
    }

    private static async ValueTask HitAsync(Player player, IAttackable target, AreaAttack use)
        => await SkillUse.HitAsync(player, target, use.Entry, use.Center, use.IsCombo).ConfigureAwait(false);

    private static int GetExtraProjectiles(Player player) => (int)player.Attributes![Stats.SkillExtraProjectiles];

    private static void ShareElectricSpike(Player player)
    {
        foreach (var member in player.Party?.PartyList.OfType<Player>() ?? [])
        {
            if (member != player && member.CurrentMap == player.CurrentMap && SkillUse.IsNear(player.Position, member.Position, player.InfoRange))
            {
                member.ShareElectricSpike();
            }
        }
    }

    /// <summary>Selects who is hit how often. In each round, every target can be hit once.</summary>
    private static List<(IAttackable Target, int Round)> GetHits(Player player, AreaSkillSettings? settings, AreaAttack use, IReadOnlyList<IAttackable> targets)
    {
        if (settings is null)
        {
            return [.. targets.Select(x => (x, 0))];
        }

        var filter = new FrustumBasedTargetFilter(settings.FrustumStartWidth, settings.FrustumEndWidth, settings.FrustumDistance, settings.ProjectileCount);
        var hasLanes = settings is { UseFrustumFilter: true, ProjectileCount: > 1 };
        var maximumPerTarget = Math.Max(1, settings.MaximumNumberOfHitsPerTarget);
        var rounds = hasLanes ? settings.ProjectileCount + GetExtraProjectiles(player) : maximumPerTarget;
        var maximum = settings.MaximumNumberOfHitsPerAttack > 0 ? settings.MaximumNumberOfHitsPerAttack : int.MaxValue;
        var result = new List<(IAttackable, int)>();
        var counts = new Dictionary<IAttackable, int>();
        for (var round = 0; round < rounds; round++)
        {
            foreach (var target in targets)
            {
                var count = counts.GetValueOrDefault(target);
                if (result.Count >= maximum)
                {
                    return result;
                }

                if (count < maximumPerTarget
                    && (!hasLanes || target.Id == use.ExtraTargetId || filter.IsTargetWithinBounds(player.Position, target.Position, use.Rotation, round, rounds - settings.ProjectileCount))
                    && (count < Math.Max(1, settings.MinimumNumberOfHitsPerTarget) || result.Count < settings.MinimumNumberOfHitsPerAttack || player.Random.NextRandomBool())
                    && IsReached(player, target, settings))
                {
                    counts[target] = count + 1;
                    result.Add((target, round));
                }
            }
        }

        return result;
    }

    private static bool IsReached(Player player, IAttackable target, AreaSkillSettings settings)
        => settings.HitChancePerDistanceMultiplier is <= 0 or >= 1
            || player.Random.NextRandomBool(Math.Pow(settings.HitChancePerDistanceMultiplier, player.Position.EuclideanDistanceTo(target.Position)));

    private sealed record AreaAttack(SkillEntry Entry, Point Center, byte Rotation, ushort ExtraTargetId, bool IsCombo);
}
