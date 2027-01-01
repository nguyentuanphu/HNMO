// <copyright file="SkillUse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

using System.ComponentModel;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SpeedChecks;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Persistence;

/// <summary>What all attacks and skills of players have in common.</summary>
internal static class SkillUse
{
    /// <summary>How many tiles a target can be farther away, because of the way from the client to the server.</summary>
    public const int RangeTolerance = 2;

    private const int MaximumReplacedSkills = 10;

    /// <summary>Determines whether two places aren't farther from each other than a range.</summary>
    /// <param name="first">The first place.</param>
    /// <param name="second">The second place.</param>
    /// <param name="range">The range.</param>
    /// <returns><c>true</c>, if they aren't.</returns>
    /// <remarks>Unconfirmed: the straight distance counts, without its decimals, as for monsters.</remarks>
    public static bool IsNear(Point first, Point second, int range) => (int)first.EuclideanDistanceTo(second) <= range;

    /// <summary>Determines whether a player can use skills now.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if nothing holds it.</returns>
    /// <remarks>Unconfirmed: who is stunned or asleep can't attack, as for monsters.</remarks>
    public static bool CanAct(Player player)
        => player is { IsAlive: true, IsTeleporting: false, CurrentMap: not null, Attributes: { } attributes } && attributes[Stats.IsStunned] <= 0 && attributes[Stats.IsAsleep] <= 0;

    /// <summary>Determines whether somebody is within reach.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="range">The range of the attack.</param>
    /// <returns><c>true</c>, if the target lives and is near enough on the same map.</returns>
    public static bool IsInReach(Player player, IAttackable target, int range)
        => target is { IsAlive: true, IsTeleporting: false } && target.CurrentMap is { } map && map == player.CurrentMap && IsNear(player.Position, target.Position, range + RangeTolerance);

    /// <summary>Determines whether a player can attack a target now.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="range">The range of the attack.</param>
    /// <returns><c>true</c>, if it can.</returns>
    public static bool CanAttack(Player player, IAttackable target, int range)
        => target != player
            && !player.IsDuelSpectator
            && CanAct(player)
            && IsInReach(player, target, range)
            && !player.IsInSafezone
            && !target.IsInSafezone
            && player.GameContext.SkillRules.IsHostile(player, target)
            && PlayerFights.AreAllowed(player, target)
            && IsAllowedForBot(player, target);

    /// <summary>Begins to use a skill: checks it, starts the time until the next use and takes the costs.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The learned skill.</param>
    /// <returns><c>false</c>, if the player can't use it now. Then it costs nothing.</returns>
    public static bool TryBegin(Player player, SkillEntry skill)
        => skill.Skill is { } definition
            && CanUse(player, definition)
            && CheckSkillCooldown(player, definition.Number)
            && player.GameContext.SkillRules.TryStartDelay(player, definition.Number)
            && player.TryPay(GetCosts(player, definition));

    /// <summary>Checks the optional opt-in <see cref="IGameContext.SkillCooldownGuard"/> (passthrough when null, disabled, or Classic).</summary>
    /// <param name="player">The player.</param>
    /// <param name="skillNumber">The skill number.</param>
    /// <returns><c>true</c> if allowed or disabled; otherwise, <c>false</c>.</returns>
    public static bool CheckSkillCooldown(Player player, short skillNumber)
    {
        if (player.GameContext.SkillCooldownGuard is not { } guard)
        {
            return true;
        }

        if (!guard.IsEnabledForSeason(SeasonRegistry.ToFeatureSeasonKey(player.GameContext.Realm)))
        {
            return true;
        }

        var isLearned = player.SkillList?.GetSkill((ushort)skillNumber) is not null;
        var attackSpeed = (int)(player.Attributes?[Stats.AttackSpeed] ?? 0);
        return guard.EvaluateAndRecord(
            player.SelectedCharacter?.GetId() ?? Guid.Empty,
            skillNumber,
            attackSpeed,
            guard.DefaultPolicy,
            isLearned).IsAllowed;
    }

    /// <summary>Determines whether a player has everything which a skill needs.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if nothing is missing.</returns>
    public static bool CanUse(Player player, Skill skill)
        => CanAct(player)
            && CastleSiegeSkillSwitch.CanUseSkill(player, skill)
            && skill.Requirements.All(x => x.Attribute is null || player.Attributes![x.Attribute] >= x.MinimumValue)
            && GetCosts(player, skill).All(x => player.Attributes![x.Attribute] >= x.Amount)
            && player.GameContext.SkillRules.HasEquipment(player, skill);

    /// <summary>Gets what a skill costs.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The attributes and the amounts.</returns>
    /// <remarks>Unconfirmed: the reduction also counts for the mana which Infinity Arrow adds.</remarks>
    public static IReadOnlyList<(AttributeDefinition Attribute, float Amount)> GetCosts(Player player, Skill skill)
    {
        var attributes = player.Attributes!;
        return [.. skill.ConsumeRequirements.Where(x => x.Attribute is not null).Select(x => (x.Attribute!, GetCost(x.Attribute!, x.MinimumValue)))];

        float GetCost(AttributeDefinition attribute, int amount)
        {
            var cost = attribute == Stats.CurrentMana
                ? (amount + attributes[Stats.SkillExtraManaCost]) * (1 - attributes[Stats.ManaUsageReduction])
                : attribute == Stats.CurrentAbility ? amount * (1 - attributes[Stats.AbilityUsageReduction]) : amount;
            return Math.Max(0, cost);
        }
    }

    /// <summary>Hits a target with a skill, and lets the plug-in of the skill add something to it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="skill">The learned skill.</param>
    /// <param name="center">The place at which the skill was aimed.</param>
    /// <param name="isCombo">Whether the skill completed a combo.</param>
    /// <returns><c>true</c>, if there was an attack, which can be a miss.</returns>
    /// <remarks>Unconfirmed: a skill with several hits rolls each of them, and its plug-in is asked once, with the last hit.</remarks>
    public static async ValueTask<bool> HitAsync(Player player, IAttackable target, SkillEntry skill, Point center, bool isCombo)
    {
        if (player.SkillList?.GetAttackSkill(skill) is not { } attack)
        {
            return false;
        }

        HitInfo? last = null;
        for (var i = 0; i < Math.Max((short)1, skill.Skill!.NumberOfHitsPerAttack) && await player.AttackAsync(target, attack, isCombo).ConfigureAwait(false) is { } hit; i++)
        {
            last = hit.Hit;
        }

        if (last is not null && FindStrategy<IAreaSkillPlugIn>(player, skill.Skill) is { } plugIn)
        {
            await plugIn.AfterTargetGotAttackedAsync(player, target, skill, center, last).ConfigureAwait(false);
        }

        return last is not null;
    }

    /// <summary>Attacks others around the first target with the same skill. Its plug-in isn't asked again.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The learned skill.</param>
    /// <param name="targets">The others.</param>
    /// <returns>The task.</returns>
    public static async ValueTask HitOthersAsync(Player player, SkillEntry skill, IEnumerable<IAttackable> targets)
    {
        if (player.SkillList?.GetAttackSkill(skill) is { } attack)
        {
            foreach (var other in targets)
            {
                await player.AttackAsync(other, attack).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Gets those around a place whom the player can attack.</summary>
    /// <param name="player">The player.</param>
    /// <param name="center">The place.</param>
    /// <param name="range">The largest distance to it.</param>
    /// <returns>Those who are there, in the order of the map.</returns>
    public static IReadOnlyList<IAttackable> GetEnemies(Player player, Point center, int range)
        => [.. player.CurrentMap?.GetAttackablesInRange(center, range).Where(x => CanAttack(player, x, byte.MaxValue)) ?? []];

    /// <summary>Pushes a target away from the attacker.</summary>
    /// <param name="player">The attacker.</param>
    /// <param name="target">The target.</param>
    /// <param name="distance">The number of tiles; <c>null</c> to let the chance of the player decide.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: only who is hit and lives is pushed.</remarks>
    public static ValueTask PushAsync(Player player, IAttackable target, int? distance)
    {
        if (!target.IsAlive || target is not IMovable movable || target.CurrentMap?.Terrain is not { } terrain)
        {
            return default;
        }

        var (from, to) = (player.Position, target.Position);
        var place = distance is { } tiles
            ? SkillPush.GetPosition(from, to, tiles, terrain, player.Random)
            : SkillPush.GetPositionByChance(from, to, player.Attributes?[Stats.MasteryMoveTargetChance] ?? 0, terrain, player.Random);
        return place == to ? default : movable.MoveAsync(place);
    }

    /// <summary>Gets the skill which a skill of the master tree replaces in the end.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns>The first one; the skill itself if it replaces nothing.</returns>
    public static Skill GetBaseSkill(Skill skill)
    {
        for (var i = 0; i < MaximumReplacedSkills && skill.MasterDefinition?.ReplacedSkill is { } replaced; i++)
        {
            skill = replaced;
        }

        return skill;
    }

    /// <summary>Asks the plug-ins whether an attack comes too early.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill; <c>null</c> for an attack without one.</param>
    /// <returns><c>true</c> if it doesn't.</returns>
    public static async ValueTask<bool> IsInTimeAsync(Player player, Skill? skill)
    {
        if (!await CheatChecks.IsAllowedAsync(player, (x, args) => x.AttackCheatCheckAsync(player, args), SpeedHackViolationSeverity.None).ConfigureAwait(false))
        {
            return false;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IAttackSpeedCheckPlugIn>() is not { } plugIn)
        {
            return true;
        }

        var args = new CancelEventArgs();
        await plugIn.AttackCheatCheckAsync(player, skill, args).ConfigureAwait(false);
        return !args.Cancel;
    }

    /// <summary>Finds the plug-in for a skill, or for the one which it replaces.</summary>
    /// <typeparam name="T">The kind of plug-in.</typeparam>
    /// <param name="player">The player.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The plug-in, if there is one.</returns>
    public static T? FindStrategy<T>(Player player, Skill? skill)
        where T : class, IStrategyPlugIn<short>
    {
        for (var i = 0; i <= MaximumReplacedSkills && skill is not null; i++)
        {
            if (player.GameContext.PlugInManager.GetStrategy<short, T>(skill.Number) is { } plugIn)
            {
                return plugIn;
            }

            skill = skill.MasterDefinition?.ReplacedSkill;
        }

        return null;
    }

    /// <summary>Shows a skill to the player and to those around it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="isEffectApplied">Whether its effect works.</param>
    /// <param name="isCombo">Whether it completed a combo.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the player also gets it, and the animation of the combo follows.</remarks>
    public static async ValueTask ShowAsync(Player player, IAttackable? target, Skill skill, bool isEffectApplied, bool isCombo = false)
    {
        await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(x => x.ShowSkillAnimationAsync(player, target, skill, isEffectApplied), true).ConfigureAwait(false);
        if (isCombo)
        {
            await player.ForEachWorldObserverAsync<IShowSkillAnimationPlugIn>(x => x.ShowComboAnimationAsync(player, target), true).ConfigureAwait(false);
        }
    }

    /// <summary>A bot never becomes an outlaw, so its skills don't hit players who are only nearby.</summary>
    private static bool IsAllowedForBot(Player player, IAttackable target)
        => player is not BotPlayer || (target as Player ?? target.Owner as Player) is not { } other || BotPvpRules.IsLegalPvpTarget(player, other);
}
